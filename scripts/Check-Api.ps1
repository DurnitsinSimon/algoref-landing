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
$updated = Request PUT $path 200 $editor @{ revision = $draft.revision; content = $content }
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
Write-Host "PASS  $base$public"
