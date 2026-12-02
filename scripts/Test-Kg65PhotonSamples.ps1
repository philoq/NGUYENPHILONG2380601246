[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
# Diagnostic samples only. No SQL writes, KG import, automatic matching or publication.
$workspace = Split-Path -Parent $PSScriptRoot
$directory = Join-Path $workspace 'docs/evidence/kg65-photon-20261112'
[IO.Directory]::CreateDirectory($directory) | Out-Null
$samples = @(
    @{ CatalogId = 2; Query = 'Chợ Đà Lạt' },
    @{ CatalogId = 23; Query = 'Dalat Palace Hotel' },
    @{ CatalogId = 34; Query = 'Bến xe liên tỉnh Đà Lạt' }
)
$results = @()
foreach ($sample in $samples) {
    if ($results.Count -gt 0) { Start-Sleep -Milliseconds 1100 }
    $url = 'https://photon.komoot.io/api/?q=' + [Uri]::EscapeDataString($sample.Query) + '&limit=5&bbox=108.25,11.75,108.65,12.1'
    $checkedAt = [DateTimeOffset]::UtcNow.ToString('o')
    try {
        $response = Invoke-WebRequest -Uri $url -TimeoutSec 12 -MaximumRedirection 0 -UserAgent 'TravelPlannerConnectivityProbe/1.0' -Headers @{ Accept = 'application/json' }
        if ($response.RawContentLength -gt 1048576) { throw 'Response too large' }
        $data = $response.Content | ConvertFrom-Json
        if ($data.type -ne 'FeatureCollection' -or $null -eq $data.features -or @($data.features).Count -gt 5) { throw 'Invalid source schema' }
        $items = @()
        foreach ($feature in $data.features) {
            $p = $feature.properties
            $kind = switch ($p.osm_type) { 'N' { 'node' }; 'W' { 'way' }; 'R' { 'relation' }; default { throw 'Invalid OSM type' } }
            $id = [long]$p.osm_id
            if ($id -le 0 -or $feature.geometry.type -ne 'Point' -or @($feature.geometry.coordinates).Count -ne 2) { throw 'Invalid feature identity/geometry' }
            $lon = [double]$feature.geometry.coordinates[0]; $lat = [double]$feature.geometry.coordinates[1]
            if ([double]::IsNaN($lat) -or [double]::IsNaN($lon) -or $lat -lt 11.75 -or $lat -gt 12.1 -or $lon -lt 108.25 -or $lon -gt 108.65) { throw 'Feature outside pilot' }
            $index = $items.Count
            $items += [pscustomobject]@{
                ExternalId = "$kind/$id"; SourceUrl = "https://www.openstreetmap.org/$kind/$id"
                Name = $p.name; HouseNumber = $p.housenumber; Street = $p.street
                SourceKindKey = $p.osm_key; SourceKindValue = $p.osm_value
                Latitude = $lat; Longitude = $lon; PositionRole = 'photon_representative_point_not_verified_entrance'
                SourceRevision = $null; SourceEditedAt = $null
                Locator = "`$.features[$index]"; AddressMeaning = 'geocoder_properties_not_verified_original_osm_address_tags'
            }
        }
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $hash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($response.Content))).Replace('-', '') } finally { $sha.Dispose() }
        $result = [pscustomobject]@{ CatalogId = $sample.CatalogId; Query = $sample.Query; Url = $url; CheckedAt = $checkedAt
            HttpStatus = [int]$response.StatusCode; State = 'received_for_manual_review'; BodyHash = $hash; Items = $items
            ErrorType = $null; PersistedToKg = $false; Published = $false }
    } catch {
        $code = $null
        if ($_.Exception.Response) { try { $code = [int]$_.Exception.Response.StatusCode } catch {} }
        $result = [pscustomobject]@{ CatalogId = $sample.CatalogId; Query = $sample.Query; Url = $url; CheckedAt = $checkedAt
            HttpStatus = $code; State = 'source_unavailable_or_invalid'; BodyHash = $null; Items = @()
            ErrorType = $_.Exception.GetType().Name; PersistedToKg = $false; Published = $false }
    }
    $results += $result
    Write-Output ([pscustomobject]@{ CatalogId = $result.CatalogId; HttpStatus = $result.HttpStatus; State = $result.State; Features = @($result.Items).Count } | ConvertTo-Json -Compress)
}
$report = [pscustomobject]@{
    Rule = 'kg65-photon-diagnostic-v1'; CollectedAt = [DateTimeOffset]::UtcNow.ToString('o')
    Network = 'current_network_not_a_hotspot_test'; Source = 'Photon public search (OpenStreetMap derived)'
    Attribution = '© OpenStreetMap contributors · ODbL'; LicenseUrl = 'https://www.openstreetmap.org/copyright'
    TermsUrl = 'https://photon.komoot.io/'; Samples = $results
    OriginalOsmRevisionAvailable = $false; AutomaticApproval = $false; SqlAccess = $false
    Note = 'Diagnostic search output only. Unknown fields remain null. Geocoder street/coordinates are not independently verified venue address/entrance.'
}
$name = 'samples-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6) + '.json'
$path = Join-Path $directory $name
[IO.File]::WriteAllText($path, ($report | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
Write-Output "Report: $path"
