param([ValidateRange(1,65535)][int]$Port = 5180)
$ErrorActionPreference = 'Stop'
$base = "http://127.0.0.1:$Port"
$editor = @{ Authorization = 'Bearer local-a' }
$other = @{ Authorization = 'Bearer local-b' }
$member = @{ Authorization = 'Bearer local-member' }

function Request($method, $path, $expected, $headers = @{}, $body = $null) {
    $params = @{ Uri = "$base$path"; Method = $method; Headers = $headers; TimeoutSec = 10; UseBasicParsing = $true }
    if ($null -ne $body) {
        $params.ContentType = 'application/json; charset=utf-8'
        $json = if ($body -is [string]) { $body } else { $body | ConvertTo-Json -Depth 12 }
        $params.Body = [Text.Encoding]::UTF8.GetBytes($json)
    }
    try {
        $response = Invoke-WebRequest @params
        $code = [int]$response.StatusCode
    } catch {
        if ($null -eq $_.Exception.Response) { throw }
        $code = [int]$_.Exception.Response.StatusCode
    }
    if ($code -ne $expected) { throw "$method $path returned $code (expected $expected)." }
    if ($code -lt 300) { return ($response.Content | ConvertFrom-Json) }
}

function Check($condition, $description) {
    if (!$condition) { throw "FAILED: $description" }
    Write-Host "OK  $description"
}

# Walks every page, so a page is found however many other pages sort before it.
function AllLandings($headers) {
    $items = @(); $offset = 0
    do {
        $page = Request GET "/api/landings?offset=$offset&limit=100" 200 $headers
        $items += @($page.items)
        $offset += 100
    } while ($offset -lt $page.total)
    [pscustomobject]@{ items = $items; total = $page.total }
}

# Expects 400 and a validation error that names the field.
function BadQuery($path, $field) {
    try {
        Invoke-WebRequest -Uri "$base$path" -Headers $editor -TimeoutSec 10 -UseBasicParsing | Out-Null
        throw "GET $path returned 200 (expected 400)."
    } catch {
        if ($null -eq $_.Exception.Response) { throw }
        $code = [int]$_.Exception.Response.StatusCode
        if ($code -ne 400) { throw "GET $path returned $code (expected 400)." }
        $text = $_.ErrorDetails.Message
        if (!$text) { $text = [IO.StreamReader]::new($_.Exception.Response.GetResponseStream()).ReadToEnd() }
        $errors = ($text | ConvertFrom-Json).errors
        if ($null -eq $errors -or $null -eq $errors.PSObject.Properties[$field]) { throw "GET ${path}: 400 does not name '$field'." }
    }
    Write-Host "OK  400 names '$field' for $path"
}

$schema = Request GET '/openapi/v1.json' 200
Check ($null -ne $schema.paths.'/api/landings') 'OpenAPI contains the editor endpoint'
Check ($null -ne $schema.paths.'/api/landings/{id}/preview'.get) 'OpenAPI contains the draft preview endpoint'
Check ($null -ne $schema.paths.'/api/catalog/courses'.get.responses.'200'.content.'application/json'.schema) 'OpenAPI describes the course search response'
$courses = '/api/catalog/courses'
$match = Request GET "${courses}?q=%20PYTHON%20" 200 $editor
Check ($match.items.Count -eq 1 -and $match.items[0].externalId -eq 'demo-a-python') 'Course search matches a partial title regardless of case'
$limited = Request GET "${courses}?limit=1" 200 $editor
Check ($limited.items.Count -eq 1) 'Empty course search honors the limit'
$otherCourses = Request GET $courses 200 $other
$exactTitle = [uri]::EscapeDataString([string]$match.items[0].title)
$otherMatch = Request GET "${courses}?q=$exactTitle" 200 $other
Check ($otherCourses.items.Count -gt 0 -and $otherMatch.items.Count -eq 0) 'Partner cannot search courses belonging to another partner'
Request GET $courses 401
Request GET $courses 403 $member
Request GET "${courses}?limit=abc" 400 $editor
Request GET "${courses}?limit=101" 400 $editor
Request POST '/api/landings' 400 $editor '{invalid'

$slug = 'smoke-' + [guid]::NewGuid().ToString('N')
$content = @{
    name = 'First version'; type = 'course'; theme = @{}
    blocks = @(
        @{ id = 'a'; type = 'heading'; props = @{ title = 'Welcome' } }
        @{ id = 'b'; type = 'promo'; props = @{ title = 'Members' }; segments = @('member') }
        @{ id = 'c'; type = 'hero'; props = @{ title = 'Hidden' }; hidden = $true }
    )
}
$draft = Request POST '/api/landings' 201 $editor @{ slug = $slug; content = $content }
$path = "/api/landings/$($draft.id)"
$preview = "$path/preview"
$public = "/api/public/landings/$slug"
$owned = Request GET $path 200 $editor
Request GET $path 401
Request GET $path 404 $other
Request GET $public 404
Check ($owned.slug -eq $slug) 'Draft is private and readable by its owner'
$createdCard = (AllLandings $editor).items | Where-Object id -eq $draft.id
Check ($null -ne $createdCard.updatedAt -and $createdCard.blockCount -eq 3) 'New card has a saved time and counts hidden blocks'

$guestPreview = Request GET $preview 200 $editor
$memberPreview = Request GET "${preview}?segment=member" 200 $editor
Check ($guestPreview.revision -eq $draft.revision -and $guestPreview.name -eq 'First version' -and
    ($guestPreview.blocks.id -join ',') -eq 'a') 'Preview defaults to guest before first publication'
Check (($memberPreview.blocks.id -join ',') -eq 'a,b') 'Member preview keeps block order and hides the hidden block'
Request GET $preview 401
Request GET $preview 403 $member
Request GET $preview 404 $other
Request GET "${preview}?segment=unknown" 400 $editor
Check ($null -eq (Request GET $path 200 $editor).publishedRevision) 'Preview leaves the draft unpublished'

$null = Request POST "$path/publish" 200 $editor @{ revision = $draft.revision }
$guestPage = Request GET $public 200
$memberPage = Request GET $public 200 $member
Check (($guestPage.blocks.id -join ',') -eq 'a') 'Guest receives the shared block only'
Check (($memberPage.blocks.id -join ',') -eq 'a,b') 'Member also receives the offer; hidden block stays hidden'

$content.name = 'Second version'
$content.blocks[0].props.title = 'Updated heading'
$content.blocks = @($content.blocks[0], $content.blocks[1])
$updated = Request PUT $path 200 $editor @{ revision = $draft.revision; content = $content }
$savedCard = (AllLandings $editor).items | Where-Object id -eq $draft.id
Check ($savedCard.blockCount -eq 2 -and [DateTimeOffset]$savedCard.updatedAt -gt [DateTimeOffset]$createdCard.updatedAt) 'Saving updates card count and saved time'
Request PUT $path 409 $editor @{ revision = $draft.revision; content = $content }
$updatedPreview = Request GET "${preview}?segment=guest" 200 $editor
Check ($updatedPreview.revision -eq $updated.revision -and $updatedPreview.name -eq 'Second version' -and
    $updatedPreview.blocks[0].props.title -eq 'Updated heading') 'Preview shows saved draft edits immediately'
Request POST "$path/publish" 409 $editor @{ revision = $draft.revision }
$oldPage = Request GET "${public}?segment=member" 200
Check ($oldPage.revision -eq $draft.revision -and $oldPage.name -eq 'First version' -and
    $oldPage.blocks[0].props.title -eq 'Welcome' -and ($oldPage.blocks.id -join ',') -eq 'a') 'Live page keeps the published version and ignores the preview segment'
$null = Request POST "$path/publish" 200 $editor @{ revision = $updated.revision }
$newPage = Request GET $public 200
Check ($newPage.name -eq 'Second version' -and $newPage.revision -eq $updated.revision) 'Second publication replaces the active revision'

# BE-02: partner landing list
$newPartner = @{ Authorization = 'Bearer local-new' }
$slugB = 'smoke-' + [guid]::NewGuid().ToString('N')
$draftB = Request POST '/api/landings' 201 $other @{ slug = $slugB; content = $content }
$draft2 = Request POST '/api/landings' 201 $editor @{ slug = 'smoke-' + [guid]::NewGuid().ToString('N'); content = $content }
$all = AllLandings $editor
Check ($all.items.Count -eq $all.total -and $all.total -ge 2) 'All pages together match the total'
Check (@($all.items.id | Select-Object -Unique).Count -eq $all.items.Count) 'No page repeats an item of another page'
Check (($all.items.id -contains $draft.id) -and ($all.items.id -contains $draft2.id)) 'Pages created by this run are found on some page'
Check (-not ($all.items.id -contains $draftB.id)) 'List contains none of another partner pages'
$card = $all.items | Where-Object id -eq $draft.id
Check ($card.slug -eq $slug -and $card.name -eq 'Second version' -and $card.type -eq 'course' -and
    $card.revision -eq $updated.revision -and $card.publishedRevision -eq $updated.revision) 'Card carries slug, draft name and type, both revisions'
Check ($card.blockCount -eq $savedCard.blockCount -and $card.updatedAt -eq $savedCard.updatedAt) 'Stale save and publication preserve draft metadata'
Check ($null -eq $all.items[0].PSObject.Properties['blocks'] -and $null -eq $all.items[0].PSObject.Properties['content']) 'Card has no blocks'
$first = Request GET '/api/landings?offset=0&limit=1' 200 $editor
$second = Request GET '/api/landings?offset=1&limit=1' 200 $editor
Check ($first.items.Count -eq 1 -and $second.items.Count -eq 1 -and $first.items[0].id -ne $second.items[0].id) 'Consecutive pages of size 1 return different IDs'
$empty = Request GET '/api/landings' 200 $newPartner
Check ($empty.total -eq 0 -and $empty.items.Count -eq 0) 'New partner gets an empty list'
Request GET '/api/landings' 401
Request GET '/api/landings?limit=0' 400 $editor
Request GET '/api/landings?limit=101' 400 $editor
Request GET '/api/landings?offset=-1' 400 $editor
BadQuery '/api/landings?limit=abc' 'limit'
BadQuery '/api/landings?offset=abc' 'offset'
BadQuery '/api/landings?limit=2147483648' 'limit'
BadQuery '/api/landings?offset=2147483648' 'offset'

Write-Host "PASS  $base$public"
