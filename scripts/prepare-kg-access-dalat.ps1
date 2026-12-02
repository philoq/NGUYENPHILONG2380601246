param([string]$InputDirectory='.tmp', [string]$OutputPath='travel_planner_api/Data/kg44-access-source-pilot.json')
$ErrorActionPreference='Stop'
# Transforms the bounded public OSM captures from the source investigation. No fetching, SQL or approvals.
$topology=Get-Content -LiteralPath (Join-Path $InputDirectory 'kg44-access-topology.json') -Raw | ConvertFrom-Json
$nodes=Get-Content -LiteralPath (Join-Path $InputDirectory 'kg44-access-selected-nodes.json') -Raw | ConvertFrom-Json
$gates=Get-Content -LiteralPath (Join-Path $InputDirectory 'kg44-access-osm.json') -Raw | ConvertFrom-Json
if($topology.remark -or $gates.remark -or $topology.elements.Count -gt 500 -or $nodes.elements.Count -ne 3) { throw 'Incomplete or unexpected OSM response.' }
$checkedAt=(Get-Item -LiteralPath (Join-Path $InputDirectory 'kg44-access-selected-nodes.json')).LastWriteTimeUtc.ToString('o')
$specs=@(
    @{ CatalogId=7; Name='Thác Datanla'; Node=13727549891L; Parking=469579002L; Road=469579003L; Label='Ứng viên đường vào bãi đỗ gần Datanla'; Context='https://visitlamdong.vn/vi/thacdatanla' },
    @{ CatalogId=8; Name='Thiền viện Trúc Lâm'; Node=13742577668L; Parking=1501063492L; Road=774894430L; Label='Ứng viên đường vào bãi đỗ phía đông Trúc Lâm'; Context='https://visitlamdong.vn/vi/thienvientruclam' },
    @{ CatalogId=9; Name='Hồ Tuyền Lâm'; Node=13742577667L; Parking=1501063491L; Road=1453405661L; Label='Ứng viên đường nối bãi đỗ khu vực Tuyền Lâm'; Context='https://visitlamdong.vn/vi/hotuyenlam' }
)
$items=@(foreach($spec in $specs) {
    $node=@($nodes.elements|Where-Object { $_.type -eq 'node' -and $_.id -eq $spec.Node })
    $parking=@($topology.elements|Where-Object { $_.type -eq 'way' -and $_.id -eq $spec.Parking })
    $road=@($topology.elements|Where-Object { $_.type -eq 'way' -and $_.id -eq $spec.Road })
    if($node.Count -ne 1 -or $parking.Count -ne 1 -or $road.Count -ne 1) { throw 'Source identity missing or duplicated.' }
    $node=$node[0]; $parking=$parking[0]; $road=$road[0]
    $index=[Array]::IndexOf(@($road.nodes),$node.id)
    if($parking.tags.amenity -ne 'parking' -or $road.tags.highway -notin @('service','tertiary') -or
        $parking.nodes -notcontains $node.id -or $index -lt 0 -or $road.geometry[$index].lat -ne $node.lat -or $road.geometry[$index].lon -ne $node.lon -or
        $road.tags.access -in @('no','private') -or $road.tags.motor_vehicle -eq 'no' -or $road.tags.motorcar -eq 'no' -or
        $node.lat -lt 11.893 -or $node.lat -gt 11.911 -or $node.lon -lt 108.428 -or $node.lon -gt 108.455) { throw 'Topology, restrictions or coordinates changed; review required.' }
    $proof=@{ nodeId=$node.id; nodeVersion=$node.version; nodeChangedAt=$node.timestamp; parkingWayId=$parking.id; parkingWayVersion=$parking.version;
        roadWayId=$road.id; roadWayVersion=$road.version; highway=$road.tags.highway; sharedNode=$true; contextUrl=$spec.Context;
        datasetTimestamp=$topology.osm3s.timestamp_osm_base; bindingVerified=$false }
    $note="Ứng viên đối chiếu, chưa xác nhận phục vụ địa điểm này. OSM node/$($node.id) v$($node.version) thuộc biên way/$($parking.id) v$($parking.version) và đường way/$($road.id) v$($road.version); không phải tâm bãi đỗ. Mốc dữ liệu Overpass: $($topology.osm3s.timestamp_osm_base.ToString('o')). Tags chưa xác nhận quyền ô tô, chiều vào/ra hoặc thời lượng đi bộ. Không có khoảng hiệu lực. Trang du lịch $($spec.Context) xác nhận bối cảnh địa danh, không xác nhận đúng nút đường này. © OpenStreetMap contributors."
    @{ catalogId=$spec.CatalogId; name=$spec.Name; proof=$proof;
        draft=@{ entityId='00000000-0000-0000-0000-000000000000'; accessKey="osm-node-$($node.id)-parking-candidate"; label=$spec.Label; kind='parking'; mode='unknown'; status='unknown';
            latitude=$node.lat; longitude=$node.lon; positionRole='parking'; conditionState='unknown'; conditions='Chưa xác nhận quyền ô tô tiếp cận, chiều đi và quan hệ bãi đỗ với địa điểm.';
            walkMinutes=$null; sourceUrl="https://www.openstreetmap.org/node/$($node.id)"; sourceCheckedAt=$checkedAt; note=$note; validFrom=$null; validTo=$null }
    }
})
$holds=@(foreach($gate in ($gates.elements|Where-Object { $_.type -eq 'node' -and $_.tags.barrier -eq 'gate' })) {
    $duplicates=@($gates.elements|Where-Object { $_.type -eq 'node' -and $_.id -ne $gate.id -and $_.lat -eq $gate.lat -and $_.lon -eq $gate.lon })
    $roads=@($topology.elements|Where-Object { $_.tags.highway -and $_.nodes -contains $gate.id })
    if($gate.tags.locked -eq 'yes' -or $duplicates.Count -gt 0 -or @($roads|Where-Object {$_.tags.highway -notin @('footway','steps','path')}).Count -eq 0) {
        @{ nodeId=$gate.id; sourceUrl="https://www.openstreetmap.org/node/$($gate.id)"; locked=$gate.tags.locked -eq 'yes'; duplicateNodeIds=@($duplicates|ForEach-Object {$_.id}); connectedHighways=@($roads|ForEach-Object {$_.tags.highway}|Where-Object {$_}); disposition='held_not_car_endpoint' }
    }
})
@{ schema='kg4-access-source-pilot-v1'; sourceCheckedAt=$checkedAt; attribution='© OpenStreetMap contributors · ODbL'; items=$items; heldFeatures=$holds } |
    ConvertTo-Json -Depth 15 | Set-Content -LiteralPath $OutputPath -Encoding utf8
Write-Output "Prepared $($items.Count) unverified candidates; held $($holds.Count) gate features. No validity, car permission or walking time inferred."
