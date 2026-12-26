param([ValidateRange(1,65535)][int]$Port = 5180, [switch]$CheckSeed)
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

# Expects 400 and a validation error that names the field, for a request with a JSON body.
function BadBody($method, $path, $body, $field) {
    $json = $body | ConvertTo-Json -Depth 12
    try {
        Invoke-WebRequest -Uri "$base$path" -Method $method -Headers $editor -TimeoutSec 10 -UseBasicParsing `
            -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($json)) | Out-Null
        throw "$method $path returned 200 (expected 400)."
    } catch {
        if ($null -eq $_.Exception.Response) { throw }
        $code = [int]$_.Exception.Response.StatusCode
        if ($code -ne 400) { throw "$method $path returned $code (expected 400)." }
        $text = $_.ErrorDetails.Message
        if (!$text) { $text = [IO.StreamReader]::new($_.Exception.Response.GetResponseStream()).ReadToEnd() }
        $errors = ($text | ConvertFrom-Json).errors
        if ($null -eq $errors -or $null -eq $errors.PSObject.Properties[$field]) { throw "$method ${path}: 400 does not name '$field'." }
    }
    Write-Host "OK  400 names '$field' for $method $path"
}

if ($CheckSeed) {
    $seed = '/api/landings/f5e40c57-d0ad-495a-b534-4aa374ec59a'
    $course = Request GET '/api/public/landings/seed-course' 200
    $offer = Request GET '/api/public/landings/seed-course' 200 $member
    Check ($course.app -eq 'lp-editor' -and $course.version -eq 2 -and
        ($course.blocks.id -join ',') -eq 'intro' -and ($offer.blocks.id -join ',') -eq 'intro,offer' -and
        $course.blocks[0].sizes.primaryButton.base.width -eq '100%') 'Seed course has a responsive cover and member offer'
    $draftOnly = Request GET "${seed}2" 200 $editor
    Request GET '/api/public/landings/seed-draft' 404
    Check ($null -eq $draftOnly.publishedRevision -and $draftOnly.content.blocks[2].hidden) 'Seed draft includes hidden content and has no publication'
    Request GET "${seed}3" 404 $editor
    $partnerB = Request GET "${seed}3" 200 $other
    $publicB = Request GET '/api/public/landings/seed-partner-b' 200
    Check ($partnerB.content.name -eq $publicB.name) 'Partner B owns a separate publication'
    $eventDraft = Request GET "${seed}4" 200 $editor
    $eventLive = Request GET '/api/public/landings/seed-event' 200
    $sample = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../docs/examples/frontend-event-cover-export.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    Check ($eventDraft.revision -eq ($eventLive.revision + 1) -and $eventDraft.publishedRevision -eq $eventLive.revision -and
        $eventLive.blocks[0].content.title -eq $sample.blocks[0].content.title -and
        $eventDraft.content.blocks[0].content.title -ne $eventLive.blocks[0].content.title -and
        $eventLive.siteStyle.accentColor -eq $sample.siteStyle.accentColor -and
        $eventDraft.content.siteStyle.accentColor -eq '#2563EB') 'Seed festival keeps the frontend export live while edits stay private'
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

function CheckResponsiveStyles($document, $tabletWidth, $color, $description) {
    $cover = $document.blocks | Where-Object id -eq 'intro'
    $widths = $cover.props.primaryButton.style
    Check ($widths.base.width -eq '100%' -and $widths.md.width -eq $tabletWidth -and
        $widths.lg.width -eq '280px' -and $cover.props.titleStyle.base.color -eq $color -and
        $document.theme.breakpointsPx.md -eq 768 -and $document.theme.breakpointsPx.lg -eq 1200) $description
}

$example = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../docs/examples/responsive-landing.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$example.slug = 'responsive-' + [guid]::NewGuid().ToString('N')
$responsive = Request POST '/api/landings' 201 $editor $example
$draftPath = "/api/landings/$($responsive.id)"
$livePath = "/api/public/landings/$($example.slug)"
$initial = Request GET $draftPath 200 $editor
CheckResponsiveStyles $initial.content '240px' '#45218C' 'Opening the draft restores the original responsive styles'
$null = Request POST "$draftPath/publish" 200 $editor @{ revision = $initial.revision }

$cover = $initial.content.blocks | Where-Object id -eq 'intro'
$cover.props.primaryButton.style.md.width = '260px'
$cover.props.titleStyle.base.color = '#114499'
$saved = Request PUT $draftPath 200 $editor @{ revision = $initial.revision; content = $initial.content }
$reopened = Request GET $draftPath 200 $editor
CheckResponsiveStyles $reopened.content '260px' '#114499' 'Reopening restores the new color and only the edited width'
$previewPage = Request GET "$draftPath/preview" 200 $editor
CheckResponsiveStyles $previewPage '260px' '#114499' 'Preview uses the saved responsive styles'
$liveBefore = Request GET $livePath 200
CheckResponsiveStyles $liveBefore '240px' '#45218C' 'Visitors keep the original styles while the draft changes'
$null = Request POST "$draftPath/publish" 200 $editor @{ revision = $saved.revision }
$liveAfter = Request GET $livePath 200
CheckResponsiveStyles $liveAfter '260px' '#114499' 'Visitors receive the edited styles after republication'

$exportPath = Join-Path $PSScriptRoot '../docs/examples/standalone-cover-export.json'
$export = Get-Content -LiteralPath $exportPath -Raw -Encoding UTF8 | ConvertFrom-Json
# The two blocks come from the standalone editor's newBlock and exportCode functions.
# The export omits IDs. Assign them once when converting it into an API document.
$coverDoc = @{
    schemaVersion = 1; name = $export.name; type = $export.type; theme = $export.theme
    blocks = @(
        @{ id = 'cover'; type = $export.blocks[0].type; props = $export.blocks[0].props }
        @{ id = 'heading'; type = $export.blocks[1].type; props = $export.blocks[1].props }
    )
}
$coverSlug = 'cover-' + [guid]::NewGuid().ToString('N')
$coverDraft = Request POST '/api/landings' 201 $editor @{ slug = $coverSlug; content = $coverDoc }
$coverPath = "/api/landings/$($coverDraft.id)"
$coverPublic = "/api/public/landings/$coverSlug"
$null = Request POST "$coverPath/publish" 200 $editor @{ revision = $coverDraft.revision }

$coverBlock = $coverDoc.blocks[0]
$coverBlock.props.theme = 'light'
$coverBlock.props.title = $coverBlock.props.title.Replace("`n", ' ')
# In this prototype the text elements are keyed by their position: heading 1, primary button 3.
$coverBlock.props | Add-Member -NotePropertyName '_tx' -NotePropertyValue @{
    '1' = @{ col = 'var(--lp-accent)' }
    '3' = @{ fs = 18; dx = 24; dy = 12 }
}
$copyProps = $coverBlock.props | ConvertTo-Json -Depth 12 | ConvertFrom-Json
$coverDoc.blocks = @(
    $coverDoc.blocks[1]
    @{ id = 'cover-copy'; type = 'hero'; props = $copyProps; hidden = $true }
    $coverBlock
)
$coverSaved = Request PUT $coverPath 200 $editor @{ revision = $coverDraft.revision; content = $coverDoc }
$coverReopened = Request GET $coverPath 200 $editor
$coverPreview = Request GET "$coverPath/preview" 200 $editor
$coverBefore = Request GET $coverPublic 200
$null = Request POST "$coverPath/publish" 200 $editor @{ revision = $coverSaved.revision }
$coverAfter = Request GET $coverPublic 200

Check ($coverSaved.revision -eq ($coverDraft.revision + 1) -and $coverReopened.revision -eq $coverSaved.revision -and
    ($coverReopened.content.blocks.id -join ',') -eq 'heading,cover-copy,cover' -and
    $coverReopened.content.blocks[1].hidden -and $coverReopened.content.blocks[1].props._tx.'1'.col -eq 'var(--lp-accent)') 'Reopened prototype document keeps the new order and hidden copy'
Check ($coverBefore.revision -eq $coverDraft.revision -and ($coverBefore.blocks.id -join ',') -eq 'cover,heading' -and
    $coverBefore.blocks[0].props.theme -eq 'dark' -and $null -eq $coverBefore.blocks[0].props._tx) 'Original publication keeps the dark cover until republished'
Check (($coverPreview.blocks.id -join ',') -eq 'heading,cover' -and ($coverAfter.blocks.id -join ',') -eq 'heading,cover' -and
    $coverPreview.revision -eq $coverSaved.revision -and $coverAfter.revision -eq $coverSaved.revision) 'Preview and new publication keep order and omit the hidden copy'
$coverViews = [ordered]@{
    'Reopened draft' = $coverReopened.content
    'Preview' = $coverPreview
    'New publication' = $coverAfter
}
foreach ($view in $coverViews.GetEnumerator()) {
    $props = ($view.Value.blocks | Where-Object id -eq 'cover').props
    Check ($props.theme -eq 'light' -and $props.align -eq 'left' -and $props.media -and
        $props.title -eq $coverBlock.props.title -and $props._tx.'1'.col -eq 'var(--lp-accent)' -and
        $props._tx.'3'.fs -eq 18 -and $props._tx.'3'.dx -eq 24 -and $props._tx.'3'.dy -eq 12) "$($view.Key) keeps the cover variant, title, color, and button typography and offsets"
}

$coverDoc.blocks = @($coverDoc.blocks[0], $coverBlock)
$null = Request PUT $coverPath 200 $editor @{ revision = $coverSaved.revision; content = $coverDoc }
$coverWithoutCopy = Request GET $coverPath 200 $editor
Check (($coverWithoutCopy.content.blocks.id -join ',') -eq 'heading,cover') 'Removing the copy from the document removes it from the stored draft'

# Direct lp-editor v2 round trip. No field mapping or generated block IDs.
$native = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../docs/examples/frontend-event-cover-export.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$nativeSlug = "editor-$([guid]::NewGuid().ToString('N'))"
$created = Request POST '/api/landings' 201 $editor @{ slug = $nativeSlug; content = $native }
$path = "/api/landings/$($created.id)"
$live = "/api/public/landings/$nativeSlug"
$null = Request POST "$path/publish" 200 $editor @{ revision = $created.revision }
$block = $native.blocks[0]
$block.sizes = @{ primaryButton = @{ base = @{ width = '100%' }; md = @{ width = '240px' }; lg = @{ width = '280px' } } }
$block.offsets = @{ title = @{ base = @{ x = 0; y = -8 } } }
$block | Add-Member -NotePropertyName extraStyle -NotePropertyValue @{ animation = 'fade' }
$native.blocks += @(
    @{ id = 'private'; type = 'promo'; segments = @('member'); content = @{ title = 'Member' } }
    @{ id = 'excluded'; type = 'promo'; hidden = $true }
)
$update = @{ revision = $created.revision; content = $native }
$null = Request PUT $path 404 $other $update
$saved = Request PUT $path 200 $editor $update
$null = Request PUT $path 409 $editor $update
$update.revision = $saved.revision
$native.version = 3
$null = Request PUT $path 400 $editor $update
$native.version = 2
$native.blocks[1].id = $block.id
$null = Request PUT $path 400 $editor $update
$again = Request GET $path 200 $editor
$b = $again.content.blocks[0]
Check ($again.revision -eq $saved.revision -and $again.content.blocks[1].id -eq 'private' -and
    $again.content.app -eq 'lp-editor' -and $again.content.version -eq 2 -and $again.content.siteStyle.accentColor -eq '#7C3AED' -and
    $b.id -eq $block.id -and $b.type -eq 'cover' -and $b.content.title -eq $block.content.title -and
    $b.extraStyle.animation -eq 'fade' -and $b.offsets.title.base.y -eq -8 -and $b.sizes.primaryButton.base.width -eq '100%') 'Native draft preserves HTML, mobile settings and extra fields after rejected writes'
$guestView = Request GET "$path/preview" 200 $editor
$previous = Request GET $live 200
Check ($guestView.blocks.Count -eq 1 -and $guestView.blocks[0].sizes.primaryButton.md.width -eq '240px' -and
    $previous.revision -eq $created.revision -and $null -eq $previous.blocks[0].sizes.primaryButton) 'Native preview changes independently of publication'
$null = Request POST "$path/publish" 200 $editor @{ revision = $saved.revision }
$guestView = Request GET $live 200
$memberView = Request GET $live 200 $member
Check ($guestView.blocks.Count -eq 1 -and $guestView.blocks[0].sizes.primaryButton.lg.width -eq '280px' -and
    ($memberView.blocks.id -join ',') -eq "$($block.id),private" -and
    $null -eq $memberView.blocks[1].PSObject.Properties['segments']) 'Native publication respects visibility and keeps responsive styles'
# Use only a new copy for destructive checks. The source must stay published.
$copySlug = "copy-$([guid]::NewGuid().ToString('N'))"
Request POST "$path/duplicate" 401
Request POST "$path/duplicate" 404 $other
Request POST "$path/duplicate?slug=$nativeSlug" 409 $editor
Request POST "$path/duplicate?slug=BAD" 400 $editor
$duplicate = Request POST "$path/duplicate?slug=$copySlug" 201 $editor
Check ($duplicate.id -and $duplicate.id -ne $created.id -and $duplicate.slug -eq $copySlug -and
    $duplicate.revision -eq 1 -and $null -eq $duplicate.publishedRevision -and
    $duplicate.content.blocks[2].hidden -and $duplicate.content.blocks[1].segments[0] -eq 'member') 'Duplicate has independent identity and copies the full private draft'
$copyPath = "/api/landings/$($duplicate.id)"
$copyPublic = "/api/public/landings/$copySlug"
Request GET $copyPublic 404
$rev = @{ revision = 1 }
$null = Request POST "$copyPath/publish" 200 $editor $rev
Request DELETE "${copyPath}?revision=1" 409 $editor
Request POST "$copyPath/unpublish" 404 $other $rev
Request POST "$copyPath/unpublish" 401 @{} $rev
Request POST "$copyPath/unpublish" 409 $editor @{ revision = 2 }
$null = Request GET $copyPublic 200
$unpublished = Request POST "$copyPath/unpublish" 200 $editor $rev
Check ($null -eq $unpublished.publishedRevision -and $unpublished.revision -eq 1) 'Unpublish preserves draft revision'
Request GET $copyPublic 404
$null = Request POST "$copyPath/unpublish" 200 $editor $rev
$null = Request POST "$copyPath/publish" 200 $editor $rev
$restored = Request GET $copyPublic 200
Check ($restored.revision -eq 1) 'Unchanged publication can be restored'
$duplicate.content.name = 'Edited copy'
$modified = Request PUT $copyPath 200 $editor @{ revision = 1; content = $duplicate.content }
Request POST "$copyPath/unpublish" 409 $editor $rev
$null = Request POST "$copyPath/unpublish" 200 $editor @{ revision = $modified.revision }
$draftOnly = Request GET $copyPath 200 $editor
Check ($draftOnly.content.name -eq 'Edited copy' -and $null -eq $draftOnly.publishedRevision) 'Unpublish preserves newer unpublished edits'
Request DELETE $copyPath 400 $editor
Request DELETE "${copyPath}?revision=1" 409 $editor
Request DELETE "${copyPath}?revision=2" 404 $other
Request DELETE "${copyPath}?revision=2" 401
Request DELETE "${copyPath}?revision=2" 204 $editor
Request DELETE "${copyPath}?revision=2" 404 $editor
Request GET $copyPath 404 $editor
Request GET $copyPublic 404
$original = Request GET $live 200
Check ($original.name -eq $again.content.name -and $original.revision -eq $saved.revision -and
    (AllLandings $editor).items.id -notcontains $duplicate.id) 'Deleted copy leaves the list and the original stays live'

# BE-04: calculator block settings
function CalcDocument($price) {
    @{
        app = 'lp-editor'; version = 2; name = 'Calculator'; type = 'course'; siteStyle = @{}
        blocks = @(@{
            id = 'calc'; type = 'calculator'; min = 4; max = 48; step = 4; 'default' = 16; pricePer = $price
            discounts = @(@{ 'from' = 16; pct = 10 }, @{ 'from' = 32; pct = 20 })
        })
    }
}

$calcExample = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../docs/examples/calculator-landing.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$calcExample.slug = 'calc-' + [guid]::NewGuid().ToString('N')
$calcDraft = Request POST '/api/landings' 201 $editor $calcExample
$calcPath = "/api/landings/$($calcDraft.id)"
$calcBlock = $calcDraft.content.blocks | Where-Object id -eq 'calc'
Check (($calcDraft.content.blocks.id -join ',') -eq 'intro,calc' -and $calcBlock.pricePer -eq 1400 -and
    $calcBlock.'default' -eq 16 -and $calcBlock.discounts[1].pct -eq 20) 'Calculator block is saved as sent, next to a cover'
$calcText = Request POST '/api/landings' 201 $editor @{ slug = 'calc-' + [guid]::NewGuid().ToString('N'); content = (CalcDocument '1400') }
Check ($calcText.content.blocks[0].pricePer -is [string] -and $calcText.content.blocks[0].pricePer -eq '1400') 'POST accepts a string price and stores it unchanged'
$calcSaved = Request PUT $calcPath 200 $editor @{ revision = $calcDraft.revision; content = (CalcDocument '1500') }
Check ($calcSaved.revision -eq ($calcDraft.revision + 1) -and $calcSaved.content.blocks[0].pricePer -eq '1500') 'PUT accepts a string price and raises the revision'

$badCalc = CalcDocument 1400
$badCalc.blocks[0]['default'] = 17
BadBody PUT $calcPath @{ revision = $calcSaved.revision; content = $badCalc } 'content.blocks[0].default'
$calcAfter = Request GET $calcPath 200 $editor
Check ($calcAfter.revision -eq $calcSaved.revision -and $calcAfter.content.blocks[0].pricePer -eq '1500' -and
    $calcAfter.content.blocks[0].'default' -eq 16) 'Rejected save keeps the stored document and its revision'
BadBody POST '/api/landings' @{ slug = 'calc-' + [guid]::NewGuid().ToString('N'); content = $badCalc } 'content.blocks[0].default'
$legacyCalc = @{ schemaVersion = 1; name = 'Old'; type = 'course'; theme = @{}; blocks = @(@{ id = 'calc'; type = 'calculator'; props = @{} }) }
BadBody POST '/api/landings' @{ slug = 'calc-' + [guid]::NewGuid().ToString('N'); content = $legacyCalc } 'content.blocks[0].type'

$null = Request POST "$calcPath/publish" 200 $editor @{ revision = $calcSaved.revision }
$calcLive = Request GET "/api/public/landings/$($calcDraft.slug)" 200
Check (($calcLive.blocks | Where-Object id -eq 'calc').type -eq 'calculator') 'Published page returns the calculator block'

# BE-05: price calculation on the published page
function CalcBlock($id, $price) {
    @{
        id = $id; type = 'calculator'; min = 4; max = 48; step = 4; 'default' = 16; pricePer = $price
        discounts = @(@{ 'from' = 16; pct = 10 }, @{ 'from' = 32; pct = 20 })
    }
}
function PricePage($price) {
    @{
        app = 'lp-editor'; version = 2; name = 'Prices'; type = 'course'; siteStyle = @{}
        blocks = @(
            @{ id = 'intro'; type = 'cover'; content = @{ title = 'Lessons' } }
            (CalcBlock 'calc' $price)
            (CalcBlock 'calc/day' 1000)
            (CalcBlock 'calc%2Fday' 1200)
            ((CalcBlock 'members' 800) + @{ segments = @('member') })
            ((CalcBlock 'secret' 777) + @{ hidden = $true })
        )
    }
}

$priceSlug = 'price-' + [guid]::NewGuid().ToString('N')
$priceDraft = Request POST '/api/landings' 201 $editor @{ slug = $priceSlug; content = (PricePage 1400) }
$pricePath = "/api/landings/$($priceDraft.id)"
$calcUrl = "/api/public/landings/$priceSlug/blocks/calc/calculate"
$schemaNow = Request GET '/openapi/v1.json' 200
$requestSchema = $schemaNow.paths.'/api/public/landings/{slug}/blocks/{blockId}/calculate'.post.requestBody.content.'application/json'.schema
if ($requestSchema.'$ref') {
    $schemaKey = $requestSchema.'$ref'.Split('/')[-1]
    $requestSchema = $schemaNow.components.schemas.$schemaKey
}
Check ($requestSchema.required -contains 'quantity' -and $requestSchema.properties.quantity.type -eq 'integer') 'OpenAPI requires integer quantity'
Check ($null -ne $schemaNow.paths.'/api/public/landings/{slug}/blocks/{blockId}/calculate'.post.responses.'200'.content.'application/json'.schema) 'OpenAPI describes the calculation response'
Request POST $calcUrl 404 @{} @{ quantity = 16 }
$null = Request POST "$pricePath/publish" 200 $editor @{ revision = $priceDraft.revision }

$quote = Request POST $calcUrl 200 @{} @{ quantity = 16 }
Check ($quote.quantity -eq 16 -and $quote.subtotal -eq 22400 -and $quote.discountPct -eq 10 -and $quote.total -eq 20160 -and
    $quote.pricePerLesson -eq 1260 -and $quote.currency -eq 'RUB') '16 lessons at 1400 RUB with 10% off cost 20160 RUB, 1260 RUB per lesson'
$forged = Request POST $calcUrl 200 @{} @{ quantity = 4; pricePer = 1; discounts = @(@{ 'from' = 1; pct = 100 }) }
Check ($forged.total -eq 5600 -and $forged.discountPct -eq 0) 'The request body cannot change the price or the discounts'
BadBody POST $calcUrl @{ quantity = 17 } 'quantity'
BadBody POST $calcUrl @{ quantity = 0 } 'quantity'
BadBody POST $calcUrl @{ quantity = 52 } 'quantity'
BadBody POST $calcUrl @{ quantity = 'abc' } 'quantity'
BadBody POST $calcUrl @{} 'quantity'

$blocksPath = "/api/public/landings/$priceSlug/blocks"
$slashQuote = Request POST "$blocksPath/calc%2Fday/calculate" 200 @{} @{ quantity = 4 }
$literalQuote = Request POST "$blocksPath/calc%252Fday/calculate" 200 @{} @{ quantity = 4 }
Check ($slashQuote.total -eq 4000 -and $literalQuote.total -eq 4800) 'Slash and literal percent-encoded IDs select distinct calculators'
Request POST "$blocksPath/intro/calculate" 404 @{} @{ quantity = 16 }
Request POST "$blocksPath/missing/calculate" 404 @{} @{ quantity = 16 }
Request POST "$blocksPath/secret/calculate" 404 @{} @{ quantity = 16 }
Request POST "$blocksPath/secret/calculate" 404 $member @{ quantity = 16 }
Request POST "$blocksPath/members/calculate" 404 @{} @{ quantity = 16 }
$memberQuote = Request POST "$blocksPath/members/calculate" 200 $member @{ quantity = 16 }
Check ($memberQuote.total -eq 11520 -and $memberQuote.pricePerLesson -eq 720) 'A member can calculate the block meant for members'
Request POST '/api/public/landings/no-such-page/blocks/calc/calculate' 404 @{} @{ quantity = 16 }

# A price edit reaches the calculation only after the next publication.
$priceSaved = Request PUT $pricePath 200 $editor @{ revision = $priceDraft.revision; content = (PricePage 2000) }
$beforePublish = Request POST $calcUrl 200 @{} @{ quantity = 16 }
Check ($beforePublish.total -eq 20160) 'A draft price edit does not change the calculation before republication'
$null = Request POST "$pricePath/publish" 200 $editor @{ revision = $priceSaved.revision }
$afterPublish = Request POST $calcUrl 200 @{} @{ quantity = 16 }
Check ($afterPublish.total -eq 28800 -and $afterPublish.pricePerLesson -eq 1800) 'The new price applies after republication'
$null = Request POST "$pricePath/unpublish" 200 $editor @{ revision = $priceSaved.revision }
Request POST $calcUrl 404 @{} @{ quantity = 16 }
Write-Host 'OK  Calculation is unavailable after unpublish'

# BE-08: price preview in the editor, calculated from the saved draft
$prevPage = Request POST '/api/landings' 201 $editor @{ slug = 'preview-price-' + [guid]::NewGuid().ToString('N'); content = (PricePage 1400) }
$prevPath = "/api/landings/$($prevPage.id)"
$null = Request POST "$prevPath/publish" 200 $editor @{ revision = $prevPage.revision }
$prevSaved = Request PUT $prevPath 200 $editor @{ revision = $prevPage.revision; content = (PricePage 2000) }
$prevBlocks = "$prevPath/blocks"
$prevUrl = "$prevBlocks/calc/calculate"
$prevPublic = "/api/public/landings/$($prevPage.slug)/blocks/calc/calculate"
$prevBefore = Request GET $prevPath 200 $editor

$prevQuote = Request POST $prevUrl 200 $editor @{ quantity = 16 }
Check ($prevQuote.quantity -eq 16 -and $prevQuote.subtotal -eq 32000 -and $prevQuote.discountPct -eq 10 -and $prevQuote.total -eq 28800 -and
    $prevQuote.pricePerLesson -eq 1800 -and $prevQuote.currency -eq 'RUB') 'The editor calculates from the saved draft price before publication'
$visitorQuote = Request POST $prevPublic 200 @{} @{ quantity = 16 }
Check ($visitorQuote.total -eq 20160) 'A visitor still gets the published price while the draft differs'
$prevForged = Request POST $prevUrl 200 $editor @{ quantity = 4; pricePer = 1; discounts = @(@{ 'from' = 1; pct = 100 }) }
Check ($prevForged.total -eq 8000 -and $prevForged.discountPct -eq 0) 'The request body cannot change the draft price either'

Request POST $prevUrl 401 @{} @{ quantity = 16 }
Request POST $prevUrl 404 $other @{ quantity = 16 }
Request POST "/api/landings/$([guid]::NewGuid())/blocks/calc/calculate" 404 $editor @{ quantity = 16 }
BadBody POST "$prevUrl`?segment=other" @{ quantity = 16 } 'segment'
BadBody POST $prevUrl @{ quantity = 17 } 'quantity'
BadBody POST $prevUrl @{ quantity = 0 } 'quantity'
BadBody POST $prevUrl @{ quantity = 'abc' } 'quantity'
BadBody POST $prevUrl @{} 'quantity'

Request POST "$prevBlocks/intro/calculate" 404 $editor @{ quantity = 16 }
Request POST "$prevBlocks/missing/calculate" 404 $editor @{ quantity = 16 }
Request POST "$prevBlocks/secret/calculate" 404 $editor @{ quantity = 16 }
Request POST "$prevBlocks/secret/calculate?segment=member" 404 $editor @{ quantity = 16 }
Request POST "$prevBlocks/members/calculate" 404 $editor @{ quantity = 16 }
Request POST "$prevBlocks/members/calculate?segment=guest" 404 $editor @{ quantity = 16 }
$prevMember = Request POST "$prevBlocks/members/calculate?segment=member" 200 $editor @{ quantity = 16 }
Check ($prevMember.total -eq 11520 -and $prevMember.pricePerLesson -eq 720) 'The member segment calculates the block meant for members'
$prevSlash = Request POST "$prevBlocks/calc%2Fday/calculate" 200 $editor @{ quantity = 4 }
$prevLiteral = Request POST "$prevBlocks/calc%252Fday/calculate" 200 $editor @{ quantity = 4 }
Check ($prevSlash.total -eq 4000 -and $prevLiteral.total -eq 4800) 'Slash and literal percent-encoded IDs select distinct calculators in the editor'

$prevAfter = Request GET $prevPath 200 $editor
Check ($prevAfter.revision -eq $prevBefore.revision -and $prevAfter.publishedRevision -eq $prevBefore.publishedRevision -and
    $prevAfter.revision -eq $prevSaved.revision) 'Calculation changes neither the draft nor the published revision'
$prevSchema = Request GET '/openapi/v1.json' 200
$prevOperation = $prevSchema.paths.'/api/landings/{id}/blocks/{blockId}/calculate'.post
Check ($null -ne $prevOperation.responses.'200'.content.'application/json'.schema -and
    $null -ne ($prevOperation.parameters | Where-Object name -eq 'segment')) 'OpenAPI describes the editor calculation and its segment parameter'
$prevBody = $prevOperation.requestBody.content.'application/json'.schema
if ($prevBody.'$ref') { $prevBody = $prevSchema.components.schemas.($prevBody.'$ref'.Split('/')[-1]) }
Check ($prevBody.required -contains 'quantity' -and $prevBody.properties.quantity.type -eq 'integer') 'OpenAPI requires integer quantity in the editor request'

# BE-09: search in the partner's own list. The script file is ASCII-only, so Cyrillic words are built from code points.
function Ru([int[]]$codes) { -join ($codes | ForEach-Object { [char]$_ }) }
$ruFestival = Ru 0x0424, 0x0435, 0x0441, 0x0442, 0x0438, 0x0432, 0x0430, 0x043B, 0x044C   # Festival, capitalized
$ruMixed = Ru 0x0444, 0x0415, 0x0441, 0x0442, 0x0418, 0x0412, 0x0430, 0x043B, 0x044C      # the same word in mixed case
$ruCourse = Ru 0x041A, 0x0443, 0x0440, 0x0441                                              # Course
function SearchPage($name) {
    @{ app = 'lp-editor'; version = 2; name = $name; type = 'course'; siteStyle = @{}
       blocks = @(@{ id = 'intro'; type = 'cover'; content = @{ title = 'x' } }) }
}
function Search($headers, $query, $paging = '') {
    Request GET ('/api/landings?q=' + [uri]::EscapeDataString($query) + $paging) 200 $headers
}

$srch = 'srch' + [guid]::NewGuid().ToString('N').Substring(0, 12)
$srchA1 = Request POST '/api/landings' 201 $editor @{ slug = "$srch-alpha"; content = (SearchPage "$ruFestival $srch") }
$srchA2 = Request POST '/api/landings' 201 $editor @{ slug = "$srch-beta"; content = (SearchPage "$ruCourse 100%_$srch") }
$srchA3 = Request POST '/api/landings' 201 $editor @{ slug = "other-$srch"; content = (SearchPage 'School') }
$srchB1 = Request POST '/api/landings' 201 $other @{ slug = "$srch-bravo"; content = (SearchPage "$ruFestival $srch") }
$srchOwn = @($srchA1.id, $srchA2.id, $srchA3.id)

$srchFound = Search $editor $srch
Check ($srchFound.total -eq 3 -and @($srchFound.items | Where-Object { $srchOwn -contains $_.id }).Count -eq 3 -and
    -not ($srchFound.items.id -contains $srchB1.id)) 'Search finds the own pages by name and slug and never another partner page'
$srchCard = $srchFound.items | Where-Object id -eq $srchA1.id
Check ($srchCard.slug -eq "$srch-alpha" -and $srchCard.type -eq 'course' -and $srchCard.revision -eq 1 -and
    $null -ne $srchCard.PSObject.Properties['blockCount'] -and $null -ne $srchCard.PSObject.Properties['updatedAt']) 'Cards found by search keep the list structure'
Check ((Search $editor "  $srch  ").total -eq 3) 'Spaces around the query are ignored'
$srchAll = Request GET '/api/landings' 200 $editor
Check ((Search $editor '').total -eq $srchAll.total -and (Search $editor '   ').total -eq $srchAll.total) 'An empty query keeps the old behavior'
$srchCase = Search $editor "$ruMixed $srch"
Check ($srchCase.total -eq 1 -and $srchCase.items[0].id -eq $srchA1.id) 'Cyrillic name search ignores case'
$srchSlug = Search $editor "$srch-ALPHA"
Check ($srchSlug.total -eq 1 -and $srchSlug.items[0].id -eq $srchA1.id) 'Slug search ignores case'
Check ((Search $editor "%$srch").total -eq 0) 'Percent sign is searched literally, not as a wildcard'
$srchUnderscore = Search $editor "_$srch"
Check ($srchUnderscore.total -eq 1 -and $srchUnderscore.items[0].id -eq $srchA2.id) 'Underscore is searched literally, not as a single-character wildcard'
Check ((Search $editor "100%_$srch").total -eq 1) 'A query with both special characters finds the page that contains them'

$srchFirst = Search $editor $srch '&limit=2&offset=0'
$srchSecond = Search $editor $srch '&limit=2&offset=2'
$srchPaged = @($srchFirst.items.id) + @($srchSecond.items.id)
Check ($srchFirst.total -eq 3 -and $srchSecond.total -eq 3 -and $srchFirst.items.Count -eq 2 -and $srchSecond.items.Count -eq 1 -and
    @($srchPaged | Select-Object -Unique).Count -eq 3 -and @($srchPaged | Where-Object { $srchOwn -contains $_ }).Count -eq 3) 'Total counts all matches and the second page holds the rest'
$srchNone = Search $editor "$srch-nothing"
Check ($srchNone.total -eq 0 -and $srchNone.items.Count -eq 0) 'A query without matches gives an empty list'
$srchB = Search $other $srch
Check ($srchB.total -eq 1 -and $srchB.items[0].id -eq $srchB1.id) 'The other partner finds only their own page'
Check ((Search $newPartner $srch).total -eq 0) 'A partner without pages gets an empty result'
$srchSchema = Request GET '/openapi/v1.json' 200
Check ($null -ne ($srchSchema.paths.'/api/landings'.get.parameters | Where-Object name -eq 'q')) 'OpenAPI describes the q parameter of the list'
Request GET "/api/landings?q=$srch" 401
Request GET '/api/landings?q=x&limit=0' 400 $editor

# BE-10: status and type filters and sorting of the partner's own list
function TypedPage($name, $type) {
    @{ app = 'lp-editor'; version = 2; name = $name; type = $type; siteStyle = @{}
       blocks = @(@{ id = 'intro'; type = 'cover'; content = @{ title = 'x' } }) }
}
function Own($extra, $headers = $editor) { Request GET "/api/landings?q=$flt$extra" 200 $headers }
function SameIds($result, $expected) {
    $got = @($result.items.id | Sort-Object); $want = @($expected | Sort-Object)
    ($result.total -eq $want.Count) -and ($got.Count -eq $want.Count) -and (($got -join ',') -eq ($want -join ','))
}

$flt = 'flt' + [guid]::NewGuid().ToString('N').Substring(0, 12)
$fltDraft = Request POST '/api/landings' 201 $editor @{ slug = "$flt-a-draft"; content = (TypedPage "Draft $flt" 'event') }
$fltPub = Request POST '/api/landings' 201 $editor @{ slug = "$flt-b-published"; content = (TypedPage "Published $flt" 'school') }
$null = Request POST "/api/landings/$($fltPub.id)/publish" 200 $editor @{ revision = $fltPub.revision }
$fltChanged = Request POST '/api/landings' 201 $editor @{ slug = "$flt-c-changed"; content = (TypedPage "Changed $flt" 'group') }
$null = Request POST "/api/landings/$($fltChanged.id)/publish" 200 $editor @{ revision = $fltChanged.revision }
$fltEdited = Request PUT "/api/landings/$($fltChanged.id)" 200 $editor @{ revision = $fltChanged.revision; content = (TypedPage "Changed $flt v2" 'group') }
$fltCourse = Request POST '/api/landings' 201 $editor @{ slug = "$flt-d-course"; content = (TypedPage "Course $flt" 'course') }
$null = Request POST "/api/landings/$($fltCourse.id)/publish" 200 $editor @{ revision = $fltCourse.revision }
$fltOther = Request POST '/api/landings' 201 $other @{ slug = "$flt-e-other"; content = (TypedPage "Other $flt" 'event') }
$fltOwn = @($fltDraft.id, $fltPub.id, $fltChanged.id, $fltCourse.id)

Check ((SameIds (Own '') $fltOwn) -and -not ((Own '').items.id -contains $fltOther.id)) 'Without filters every state is listed and another partner page is not'
Check ((SameIds (Own '&status=draft') @($fltDraft.id)) -and (SameIds (Own '&status=published') @($fltPub.id, $fltCourse.id)) -and
    (SameIds (Own '&status=changed') @($fltChanged.id))) 'Status separates draft, published and changed pages'
Check ((SameIds (Own '&type=event') @($fltDraft.id)) -and (SameIds (Own '&type=school') @($fltPub.id)) -and
    (SameIds (Own '&type=group') @($fltChanged.id)) -and (SameIds (Own '&type=course') @($fltCourse.id))) 'Type filters by the type of the current draft'
Check ((SameIds (Own '&status=published&type=course') @($fltCourse.id)) -and (SameIds (Own '&status=changed&type=school') @())) 'Status and type combine'
$fltP1 = Own '&status=published&limit=1&offset=0'
$fltP2 = Own '&status=published&limit=1&offset=1'
Check ($fltP1.total -eq 2 -and $fltP2.total -eq 2 -and $fltP1.items.Count -eq 1 -and $fltP2.items.Count -eq 1 -and
    $fltP1.items[0].id -ne $fltP2.items[0].id) 'Filters keep total and paging consistent'
Check ((Own '&status=draft&limit=1' $other).total -eq 1 -and (Own '&status=draft' $other).items[0].id -eq $fltOther.id -and
    (Own '&status=published' $other).total -eq 0) 'The other partner filters only their own pages'
Check ((Own '&status=draft' $newPartner).total -eq 0) 'A partner without pages gets an empty result'

# Updated sort: the freshest save first. Order of saves above: draft, published, changed (edited later), course.
Check (((Own '&sort=updated').items.id -join ',') -eq (@($fltCourse.id, $fltChanged.id, $fltPub.id, $fltDraft.id) -join ',')) 'sort=updated puts the freshest first'
$fltBySlug = (Own '').items.id -join ','
Check (($fltBySlug -eq (@($fltDraft.id, $fltPub.id, $fltChanged.id, $fltCourse.id) -join ',')) -and
    (((Own '&sort=slug').items.id -join ',') -eq $fltBySlug)) 'The default sort is by slug'
$fltSorted = Request GET '/api/landings?sort=updated&limit=100' 200 $editor
$fltOrdered = $true; $fltSeenEmpty = $false; $fltPrev = $null
foreach ($fltItem in $fltSorted.items) {
    if ($null -eq $fltItem.updatedAt) { $fltSeenEmpty = $true; continue }
    $fltDate = [datetime]$fltItem.updatedAt
    if ($fltSeenEmpty -or ($null -ne $fltPrev -and $fltDate -gt $fltPrev)) { $fltOrdered = $false }
    $fltPrev = $fltDate
}
Check $fltOrdered 'sort=updated lists dated pages from fresh to old and pages without a date last'

# Unpublishing moves a page to draft.
$null = Request POST "/api/landings/$($fltPub.id)/unpublish" 200 $editor @{ revision = $fltPub.revision }
Check ((SameIds (Own '&status=draft') @($fltDraft.id, $fltPub.id)) -and (SameIds (Own '&status=published') @($fltCourse.id))) 'Unpublish moves a published page to draft'
$null = Request POST "/api/landings/$($fltChanged.id)/unpublish" 200 $editor @{ revision = $fltEdited.revision }
Check ((SameIds (Own '&status=changed') @()) -and (SameIds (Own '&status=draft') @($fltDraft.id, $fltPub.id, $fltChanged.id))) 'Unpublish moves a changed page to draft'

BadQuery '/api/landings?status=bogus' 'status'
BadQuery '/api/landings?type=landing' 'type'
BadQuery '/api/landings?sort=newest' 'sort'
BadQuery '/api/landings?status=Draft' 'status'
$fltSchema = Request GET '/openapi/v1.json' 200
$fltParams = @($fltSchema.paths.'/api/landings'.get.parameters | ForEach-Object { $_.name })
Check (($fltParams -contains 'status') -and ($fltParams -contains 'type') -and ($fltParams -contains 'sort')) 'OpenAPI describes status, type and sort'

if ($CheckSeed) {
    function SeedIn($slug, $extra) { (Request GET "/api/landings?q=$slug$extra" 200 $editor).total }
    Check ((SeedIn 'seed-draft' '&status=draft') -eq 1 -and (SeedIn 'seed-draft' '&status=published') -eq 0 -and (SeedIn 'seed-draft' '&status=changed') -eq 0) 'Seed draft is a draft'
    Check ((SeedIn 'seed-course' '&status=published') -eq 1 -and (SeedIn 'seed-course' '&status=draft') -eq 0 -and (SeedIn 'seed-course' '&type=course') -eq 1) 'Seed course is published'
    Check ((SeedIn 'seed-event' '&status=changed') -eq 1 -and (SeedIn 'seed-event' '&status=published') -eq 0 -and (SeedIn 'seed-event' '&status=draft') -eq 0) 'Seed festival is published with unpublished edits'
    Check ((SeedIn 'seed-partner-b' '') -eq 0 -and (Request GET '/api/landings?q=seed-partner-b' 200 $other).total -eq 1) 'The seed page of partner B stays out of partner A results'
}

# BE-11: batch restore of saved courses
$resolve = '/api/catalog/courses/resolve'
function ResolveCourses($headers, $ids) { Request POST $resolve 200 $headers @{ externalIds = $ids } }
$resCoursesA = (Request GET "${courses}?limit=100" 200 $editor).items
$resCoursesB = (Request GET "${courses}?limit=100" 200 $other).items
$resPython = $resCoursesA | Where-Object externalId -eq 'demo-a-python'
$resCSharp = $resCoursesA | Where-Object externalId -eq 'demo-a-csharp'
$resTitlesB = @($resCoursesB | ForEach-Object { $_.title })

$res1 = ResolveCourses $editor @('demo-a-python', 'demo-a-csharp')
Check ($res1.items.Count -eq 2 -and $res1.items[0].externalId -eq 'demo-a-python' -and $res1.items[0].title -eq $resPython.title -and
    $res1.items[1].externalId -eq 'demo-a-csharp' -and $res1.items[1].title -eq $resCSharp.title -and $res1.unavailableIds.Count -eq 0) 'Resolve returns externalId and title of available courses'
$res2 = ResolveCourses $editor @('demo-a-csharp', 'demo-a-python', 'demo-a-csharp', 'demo-a-python')
Check ((@($res2.items | ForEach-Object { $_.externalId }) -join ',') -eq 'demo-a-csharp,demo-a-python' -and $res2.unavailableIds.Count -eq 0) 'Resolve keeps the order of first appearance and removes repeats'
$res3 = ResolveCourses $editor @('demo-b-web', 'no-such-course', 'demo-a-python', 'demo-b-web', 'no-such-course')
Check ($res3.items.Count -eq 1 -and $res3.items[0].externalId -eq 'demo-a-python' -and
    (@($res3.unavailableIds) -join ',') -eq 'demo-b-web,no-such-course' -and
    -not (@($res3.items | ForEach-Object { $_.title }) | Where-Object { $resTitlesB -contains $_ })) 'A foreign and an unknown ID both land in unavailableIds without a title'
$res3Json = $res3 | ConvertTo-Json -Depth 5
Check (-not ($resTitlesB | Where-Object { $res3Json.Contains($_) })) 'The answer never mentions the title of a foreign course'
$res4 = ResolveCourses $other @('demo-b-design', 'demo-a-python', 'demo-b-web')
Check ((@($res4.items | ForEach-Object { $_.externalId }) -join ',') -eq 'demo-b-design,demo-b-web' -and
    (@($res4.unavailableIds) -join ',') -eq 'demo-a-python') 'The other partner restores only their own courses'
$res5 = ResolveCourses $newPartner @('demo-a-python', 'demo-b-web')
Check ($res5.items.Count -eq 0 -and $res5.unavailableIds.Count -eq 2) 'A partner without courses gets every ID as unavailable'
$res6 = ResolveCourses $editor @(1..100 | ForEach-Object { "none-$_" })
Check ($res6.items.Count -eq 0 -and $res6.unavailableIds.Count -eq 100) 'One hundred IDs are accepted'

Request POST $resolve 401 @{} @{ externalIds = @('demo-a-python') }
Request POST $resolve 403 $member @{ externalIds = @('demo-a-python') }
BadBody POST $resolve @{ externalIds = @(1..101 | ForEach-Object { "none-$_" }) } 'externalIds'
BadBody POST $resolve @{ externalIds = @(1..101 | ForEach-Object { 'demo-a-python' }) } 'externalIds'
BadBody POST $resolve @{ externalIds = @() } 'externalIds'
BadBody POST $resolve @{} 'externalIds'
BadBody POST $resolve @{ externalIds = 'demo-a-python' } 'externalIds'
BadBody POST $resolve @{ externalIds = @('demo-a-python', '') } 'externalIds'
BadBody POST $resolve @{ externalIds = @('demo-a-python', '   ') } 'externalIds'
BadBody POST $resolve @{ externalIds = @('demo-a-python', $null) } 'externalIds'
BadBody POST $resolve @{ externalIds = @(1, 2) } 'externalIds'
Request POST $resolve 400 $editor '{invalid'

$resSearch = Request GET "${courses}?q=Python" 200 $editor
Check ($resSearch.items.Count -eq 1 -and $resSearch.items[0].externalId -eq 'demo-a-python') 'The existing course search keeps working'
$resSchema = Request GET '/openapi/v1.json' 200
$resOperation = $resSchema.paths.'/api/catalog/courses/resolve'.post
$resBody = $resOperation.requestBody.content.'application/json'.schema
if ($resBody.'$ref') { $resBody = $resSchema.components.schemas.($resBody.'$ref'.Split('/')[-1]) }
Check ($null -ne $resOperation.responses.'200'.content.'application/json'.schema -and $resBody.properties.externalIds.type -eq 'array') 'OpenAPI describes the resolve request and response'

Write-Host "Editor v2: $base$live"

Write-Host "Responsive landing: $base$livePath"
Write-Host "Prototype cover: $base$coverPublic"
Write-Host "PASS  $base$public"
