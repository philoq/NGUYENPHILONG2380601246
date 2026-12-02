param([string]$OutputPath = '.tmp/kg4-operational-research.json')
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
# Fixed public targets only; no credentials, booking requests or KG writes.
$pricePath='.tmp/kg4-operational-price-candidates.json'
& (Join-Path $PSScriptRoot 'collect-kg-pricing-dalattourist.ps1') -OutputPath $pricePath
$priceCandidates=(Get-Content -LiteralPath $pricePath -Raw -Encoding UTF8 | ConvertFrom-Json).items
$sourceUrl='https://dalattourist.com.vn/dat-ve/buoc1'
$page=Invoke-WebRequest -Uri $sourceUrl -UseBasicParsing -TimeoutSec 25 -Headers @{'User-Agent'='TravelPlannerAcceptanceResearch/1.0'}
$finalUri=$page.BaseResponse.RequestMessage.RequestUri
if($null -eq $finalUri){$finalUri=$page.BaseResponse.ResponseUri}
if($page.StatusCode -ne 200 -or $page.Content.Length -gt 2000000 -or $finalUri.Host -ne 'dalattourist.com.vn' -or $finalUri.Scheme -ne 'https'){throw 'Unexpected source response.'}
$attribute=[regex]::Match($page.Content,'(?s)data-page="(.*?)"')
if(-not $attribute.Success){throw 'Product layout changed.'}
$data=[Net.WebUtility]::HtmlDecode($attribute.Groups[1].Value) | ConvertFrom-Json
$product=@($data.props.products | Where-Object {$_.id -eq 5 -and $_.slug -eq 've-tham-quan-thac-datanla'})
if($product.Count -ne 1 -or $product[0].active -ne 1 -or $product[0].is_maintenance -ne 0 -or $product[0].location_id -ne 1){throw 'Product identity/status changed.'}
$adult=@($priceCandidates | Where-Object {$_.draft.offerKey -eq 'dalattourist-ve-tham-quan-thac-datanla-adult'})
$child=@($priceCandidates | Where-Object {$_.draft.offerKey -eq 'dalattourist-ve-tham-quan-thac-datanla-child'})
if($adult.Count -ne 1 -or $child.Count -ne 1 -or [decimal]$product[0].price -ne $adult[0].draft.price.amount -or [decimal]$product[0].price_child -ne $child[0].draft.price.amount){throw 'Source changed between observations; collect again before comparing price and hours.'}
$translation=@($product[0].translations | Where-Object {$_.language.code -eq 'VI'})
if($translation.Count -ne 1){throw 'Product language changed.'}
$text=[regex]::Replace([Net.WebUtility]::HtmlDecode($translation[0].content),'<[^>]+>',' ')
$hours=[regex]::Match($text,'Giờ nhận khách\s*:\s*(\d{1,2})h(\d{2})\s*[-–]\s*(\d{1,2})h(\d{2})')
if(-not $hours.Success){throw 'No unambiguous product admission hours.'}
$notes=@($data.props.ticketNotesPage.translations | Where-Object {$_.language.code -eq 'VI'})
if($notes.Count -ne 1){throw 'Page policy language changed.'}
$policy=[regex]::Replace([Net.WebUtility]::HtmlDecode($notes[0].content),'<[^>]+>',' ')
$policy=[regex]::Replace($policy,'\s+',' ')
$parkHours=[regex]::Match($policy,'Từ\s+(\d{1,2}):(\d{2})\s+sáng đến\s+(\d{1,2}):(\d{2})')
$cutoff=[regex]::Match($policy,'ngừng nhận khách từ sau\s+(\d{1,2}):(\d{2})')
$osm=@()
foreach($target in @(@{Kind='node';Id=13727549891},@{Kind='way';Id=469579002},@{Kind='way';Id=469579003},@{Kind='node';Id=13742577667},@{Kind='way';Id=1501063491},@{Kind='way';Id=1453405661})) {
    $uri="https://api.openstreetmap.org/api/0.6/$($target.Kind)/$($target.Id).json"
    $response=Invoke-RestMethod -Uri $uri -TimeoutSec 20 -Headers @{'User-Agent'='TravelPlannerAcceptanceResearch/1.0'}
    $element=@($response.elements | Where-Object {$_.id -eq $target.Id -and $_.type -eq $target.Kind})
    if($element.Count -ne 1){throw 'Unexpected OSM identity.'}
    $e=$element[0]; $tags=[ordered]@{}
    foreach($key in @('amenity','parking','access','vehicle','motor_vehicle','motorcar','foot','barrier','locked','highway','oneway')) {
        if($e.tags.PSObject.Properties.Name -contains $key){$tags[$key]=$e.tags.$key}
    }
    $osm += [pscustomobject]@{type=$e.type;id=$e.id;version=$e.version;changedAt=$e.timestamp;latitude=$e.lat;longitude=$e.lon;nodes=$e.nodes;tags=$tags;sourceUrl="https://www.openstreetmap.org/$($e.type)/$($e.id)";checkedAt=[DateTimeOffset]::UtcNow.ToString('o')}
}
$result=[ordered]@{
    checkedAt=[DateTimeOffset]::UtcNow.ToString('o');scope='Datanla admission product #5 and candidate car endpoints Datanla/Tuyen Lam'
    product=[ordered]@{id=5;slug=$product[0].slug;sourceUrl=$sourceUrl;adultListed=[decimal]$product[0].price;childListed=[decimal]$product[0].price_child;currency='VND';reportedAdmissionFrom=('{0:00}:{1:00}' -f [int]$hours.Groups[1].Value,[int]$hours.Groups[2].Value);reportedAdmissionUntil=('{0:00}:{1:00}' -f [int]$hours.Groups[3].Value,[int]$hours.Groups[4].Value);scope='Thac 1 admission only; coaster separate';validity='unknown';tax='unknown';fees='unknown';weeklyCalendar='unknown';lastExit='unknown'}
    pagePolicy=[ordered]@{scope='Page-level amusement-park notes; not automatically applied to every product/place';reportedOpen=if($parkHours.Success){'{0:00}:{1:00}' -f [int]$parkHours.Groups[1].Value,[int]$parkHours.Groups[2].Value}else{$null};reportedClose=if($parkHours.Success){'{0:00}:{1:00}' -f [int]$parkHours.Groups[3].Value,[int]$parkHours.Groups[4].Value}else{$null};reportedAdmissionCutoff=if($cutoff.Success){'{0:00}:{1:00}' -f [int]$cutoff.Groups[1].Value,[int]$cutoff.Groups[2].Value}else{$null};freeHeightBelowCm=100;childHeightFromCm=100;childHeightBelowCm=140;taxStatementFound=($policy -match 'VAT|GTGT|thuế');effectiveDates='not_explicit';daysOfWeek='not_explicit'}
    priceReadiness=@($priceCandidates | Where-Object {$_.draft.offerKey -like '*ve-tham-quan-thac-datanla*'} | ForEach-Object {[ordered]@{offerKey=$_.draft.offerKey;amount=$_.draft.price.amount;participant=$_.draft.price.participantCategory;eligibility=$_.draft.terms.eligibilityState;validFrom=$_.draft.validFrom;validTo=$_.draft.validTo;tax=$_.draft.price.tax;fees=$_.draft.terms.feesState;components=$_.draft.terms.componentsState}})
    osm=$osm;osmAttribution='© OpenStreetMap contributors · ODbL';osmLicense='https://www.openstreetmap.org/copyright'
    safety=[ordered]@{canUseForPlanning=$false;kgWrites=0;observationDateIsNotValidity=$true;missingAccessTagIsNotVehiclePermission=$true;walkingMinutes='unknown';parkingToPlaceBinding='not_verified';carAccessValidity='unknown'}
}
$result | ConvertTo-Json -Depth 15 | Set-Content -LiteralPath $OutputPath -Encoding UTF8
Write-Output "Saved structured observations. No operational facts approved. Output: $OutputPath"
