param([string]$OutputPath = '.tmp/kg435-dalattourist-intake.json')
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
# Fixed public source only. No credentials, LLM execution, arbitrary URLs or booking actions.
$sourceUrl = 'https://dalattourist.com.vn/dat-ve/buoc1'
$robots = Invoke-WebRequest -Uri 'https://dalattourist.com.vn/robots.txt' -UseBasicParsing -TimeoutSec 20
# Fail closed on any nonempty restriction. This narrow adapter intentionally does not guess robots rules.
if ($robots.StatusCode -ne 200 -or $robots.Content -match '(?im)^\s*Disallow:\s*\S+' -or $robots.Content -notmatch '(?im)^\s*User-agent:\s*\*\s*$') {
    throw 'Robots policy changed or is ambiguous; manual source policy review required.'
}
$response = Invoke-WebRequest -Uri $sourceUrl -UseBasicParsing -TimeoutSec 25 -Headers @{ 'User-Agent' = 'TravelPlannerPriceResearch/1.0' }
$finalUri = $response.BaseResponse.RequestMessage.RequestUri
if ($null -eq $finalUri) { $finalUri = $response.BaseResponse.ResponseUri }
if ($response.StatusCode -ne 200 -or $response.Content.Length -gt 2000000 -or $finalUri.Host -ne 'dalattourist.com.vn' -or $finalUri.Scheme -ne 'https') { throw 'Unexpected source response.' }
$attribute = [regex]::Match($response.Content, '(?s)data-page="(.*?)"')
if (-not $attribute.Success) { throw 'Source layout changed; no supported product data.' }
$data = [System.Net.WebUtility]::HtmlDecode($attribute.Groups[1].Value) | ConvertFrom-Json
$notes = @($data.props.ticketNotesPage.translations | Where-Object { $_.language.code -eq 'VI' })
if ($notes.Count -ne 1) { throw 'No unambiguous Vietnamese ticket policy.' }
$policyText = [regex]::Replace([System.Net.WebUtility]::HtmlDecode($notes[0].content), '<[^>]+>', ' ')
$policyText = [regex]::Replace($policyText, '\s+', ' ')
if ($policyText -notmatch 'cao dưới 100 cm' -or $policyText -notmatch 'từ 1m đến dưới 1m4') { throw 'Child pricing rule changed; stop rather than reusing old thresholds.' }
$checked = [DateTimeOffset]::UtcNow.ToString('o')
$expected = @(
    @{ Id=5; Slug='ve-tham-quan-thac-datanla'; Key='service:admission-thac1'; Title='Vé tham quan Thác 1 Datanla'; Mandatory=$true },
    @{ Id=4; Slug='xe-truot-thac-1-khu-hoi'; Key='service:coaster-thac1-roundtrip'; Title='Xe trượt Thác 1 khứ hồi'; Mandatory=$false },
    @{ Id=3; Slug='xe-truot-thac-3-khu-hoi'; Key='service:coaster-thac3-roundtrip'; Title='Xe trượt Thác 3 khứ hồi'; Mandatory=$false }
)
$items = foreach ($spec in $expected) {
    $products = @($data.props.products | Where-Object { $_.id -eq $spec.Id -and $_.slug -eq $spec.Slug })
    if ($products.Count -ne 1 -or $products[0].active -ne 1 -or $products[0].is_maintenance -ne 0 -or $products[0].location_id -ne 1) { throw "Source identity/status changed for product $($spec.Id)." }
    $product = $products[0]
    $vietnamese = @($product.translations | Where-Object { $_.language.code -eq 'VI' })
    if ($vietnamese.Count -ne 1) { throw 'Product language/identity needs source review.' }
    $description = [System.Net.WebUtility]::HtmlDecode($vietnamese[0].content)
    if ($spec.Id -eq 4 -and $description -notmatch 'cần mua thêm vé tham quan thác') { throw 'Coaster/admission inclusion changed; manual mapping required.' }
    if ($spec.Id -eq 5 -and $description -notmatch 'Thác 1') { throw 'Admission area changed; manual identity mapping required.' }
    foreach ($category in @('adult','child')) {
        $rawAmount = if ($category -eq 'adult') { [string]$product.price } else { [string]$product.price_child }
        if ($rawAmount -notmatch '^\d{1,12}$' -or [decimal]$rawAmount -le 0) { throw 'Missing/zero/ambiguous price is not evidence of free admission.' }
        $flags = if ($spec.Id -eq 5) { @() } else { @('unsupported_conditions') }
        $rules = if ($category -eq 'child') { @(@{ minHeightCm=100; maxHeightCm=139 }) } else { @() }
        $components = if ($spec.Id -eq 4) { @(@{ componentKey='service:admission-thac1'; role='required_extra'; quantity=1 }) } else { @() }
        $note = "Dữ liệu giá từ sản phẩm #$($spec.Id), slug $($spec.Slug). Nguồn chưa công bố đủ ngày hiệu lực và thuế/phí."
        if ($category -eq 'child') { $note += ' Ngưỡng trẻ em 100 đến dưới 140 cm được biểu diễn cho đầu vào cm nguyên.' }
        if ($spec.Id -ne 5) { $note += ' Điều kiện đi kèm người lớn, cân nặng/vòng bụng và an toàn chưa được bộ quy tắc hiện tại hỗ trợ.' }
        @{
            catalogId=7; name='Thác Datanla'; draft=@{
                entityId='00000000-0000-0000-0000-000000000000'; offerKey="dalattourist-$($spec.Slug)-$category";
                sourceUrl=$sourceUrl; sourceCheckedAt=$checked; note=$note;
                price=@{ item="$($spec.Title) · $category"; amount=[decimal]$rawAmount; currencyCode='VND'; chargeUnit='per_person'; priceKind='exact';
                    participantCategory=$category; basis='listed'; tax='unknown'; mandatory=$spec.Mandatory; bookingChannel='dalattourist-online';
                    inclusions= if($spec.Id -eq 4) {'Vé xe trượt khứ hồi; cần mua thêm vé tham quan Thác 1.'} elseif($spec.Id -eq 5) {'Tham quan khu vực Thác 1; xe trượt mua riêng.'} else {'Xe trượt Thác 3 khứ hồi; chưa đối chiếu đầy đủ các khoản bao gồm.'} };
                terms=@{ itemKey=$spec.Key; serviceScope='visiting'; timezone='Asia/Ho_Chi_Minh'; eligibilityState=if($category -eq 'child'){'rules'}else{'unknown'};
                    feesState='unknown'; componentsState='unknown' };
                rules=@($rules); components=@($components); sourceReviewFlags=@($flags)
            }
        }
    }
}
@{ items=@($items) } | ConvertTo-Json -Depth 15 | Set-Content -LiteralPath $OutputPath -Encoding utf8
Write-Output "Collected $(@($items).Count) factual price candidates. No effective dates inferred; no KG approval or raw HTML retained. Output: $OutputPath"
