param(
    [string]$BaseUrl = 'http://127.0.0.1:5180'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$uri = [Uri]$BaseUrl
if (-not $uri.IsLoopback -or $uri.Scheme -notin @('http', 'https')) {
    throw 'This synthetic demo smoke test is restricted to a loopback API.'
}

$handler = New-Object System.Net.Http.HttpClientHandler
$handler.CookieContainer = New-Object System.Net.CookieContainer
$client = New-Object System.Net.Http.HttpClient($handler)
$client.BaseAddress = $uri
$client.Timeout = [TimeSpan]::FromSeconds(30)
$script:csrf = ''
$workspace = '20000000-0000-0000-0000-000000000001'
$primaryExecutive = '30000000-0000-0000-0000-000000000001'
$owner = '40000000-0000-0000-0000-000000000001'
$editor = '40000000-0000-0000-0000-000000000002'
$admin = '40000000-0000-0000-0000-000000000004'
$outsider = '40000000-0000-0000-0000-000000000005'

function Send-Api {
    param(
        [string]$Path,
        [string]$Method = 'GET',
        [object]$Body,
        [int[]]$ExpectedStatus = @(200),
        [string]$IdempotencyKey,
        [string]$CsrfOverride
    )
    $request = New-Object System.Net.Http.HttpRequestMessage(
        (New-Object System.Net.Http.HttpMethod($Method)),
        $Path
    )
    if ($Method -notin @('GET', 'HEAD')) {
        $token = $script:csrf
        if ($PSBoundParameters.ContainsKey('CsrfOverride')) { $token = $CsrfOverride }
        [void]$request.Headers.TryAddWithoutValidation('X-CSRF-TOKEN', $token)
    }
    if ($IdempotencyKey) {
        [void]$request.Headers.TryAddWithoutValidation('Idempotency-Key', $IdempotencyKey)
    }
    if ($PSBoundParameters.ContainsKey('Body')) {
        $json = ConvertTo-Json -InputObject $Body -Depth 30 -Compress
        $request.Content = New-Object System.Net.Http.StringContent(
            $json, [Text.Encoding]::UTF8, 'application/json'
        )
    }
    $response = $null
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $status = [int]$response.StatusCode
        if ($ExpectedStatus -notcontains $status) {
            throw "$Method $Path returned HTTP $status; expected $($ExpectedStatus -join '/'). Response body intentionally omitted."
        }
        if ([string]::IsNullOrWhiteSpace($text)) {
            throw "$Method $Path returned an empty response instead of the documented JSON shape."
        }
        $result = ConvertFrom-Json -InputObject $text
        if ($status -lt 400) {
            if ($null -eq $result.PSObject.Properties['data']) {
                throw "$Method $Path did not return the required data envelope."
            }
        } elseif (-not $result.code -or -not $result.traceId) {
            throw "$Method $Path did not return a structured problem with code and traceId."
        }
        return $result
    } finally {
        if ($response) { $response.Dispose() }
        $request.Dispose()
    }
}

function Assert-That {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw "FAIL: $Message" }
    Write-Output "PASS: $Message"
}

function Sign-In {
    param([string]$Persona)
    $session = (Send-Api -Path '/api/session').data
    $script:csrf = $session.csrfToken
    if (-not $session.demoEnabled) {
        throw 'Demo authentication is unavailable. Use the explicitly enabled local Development build, never a hosted environment.'
    }
    [void](Send-Api -Path '/api/auth/demo' -Method POST -Body @{ personaId = $Persona })
    $session = (Send-Api -Path '/api/session').data
    $script:csrf = $session.csrfToken
    if (-not $session.authenticated -or $session.user.id -ne $Persona) {
        throw 'Synthetic sign-in did not establish the requested server-side session.'
    }
}

function Resolve-RequiredClaims {
    param([string]$Scope, [object]$Draft)
    $current = $Draft
    foreach ($claim in @($Draft.claims | Where-Object { $_.required -and $_.check -ne 'supported' })) {
        $eligibleIds = @($current.evidence | Where-Object { $_.eligible } | ForEach-Object { $_.id })
        $ids = @($claim.evidenceIds | Where-Object { $eligibleIds -contains $_ })
        if ($ids.Count -eq 0) { throw 'No eligible supporting material exists for the synthetic claim check.' }
        $current = (Send-Api -Path "$Scope/drafts/$($current.id)/claims/check" -Method POST -Body @{
            expectedVersion = $current.version
            versionId = $current.currentVersionId
            claimId = $claim.id
            check = 'supported'
            evidenceIds = $ids
            rationale = 'Synthetic editorial review: the displayed source passage and exact cleared statement support this test claim.'
        }).data
    }
    return $current
}

function Approve-Current {
    param([string]$Scope, [object]$Draft)
    $current = Resolve-RequiredClaims -Scope $Scope -Draft $Draft
    if ($current.state -ne 'inReview') {
        $current = (Send-Api -Path "$Scope/drafts/$($current.id)/submit" -Method POST -Body @{
            expectedVersion = $current.version; versionId = $current.currentVersionId
            note = 'Synthetic smoke review submission.'
        }).data
    }
    return (Send-Api -Path "$Scope/drafts/$($current.id)/approve" -Method POST -Body @{
        expectedVersion = $current.version; versionId = $current.currentVersionId
        note = 'Synthetic exact-version approval after evidence review.'
    }).data
}

try {
    Sign-In -Persona $admin
    $run = [Guid]::NewGuid().ToString('N').Substring(0, 10)
    $profile = (Send-Api -Path "/api/workspaces/$workspace/executives" -Method POST -ExpectedStatus @(200, 201) -Body @{
        name = "Synthetic smoke executive $run"; title = 'Operations executive'
        audience = 'B2B operations leaders'; positioning = 'Practical, measured improvements'
        sensitiveTopics = 'Unannounced financials'; examples = 'Small operational experiments'
        ownerAccountId = $owner
    }).data
    Assert-That -Condition ($profile.id -and -not $profile.capabilities.readPrivate) -Message 'Admin provisions a profile without implicitly gaining private content access.'
    $members = (Send-Api -Path "/api/workspaces/$workspace/members").data
    $ownerMember = @($members | Where-Object { $_.account.id -eq $owner })[0]
    if (-not $ownerMember) { throw 'Synthetic owner is not a workspace member.' }
    if ($null -eq $ownerMember.PSObject.Properties['scopedGrants']) {
        throw 'Member response lacks authoritative scoped grants; do not broaden workspace role unions.'
    }
    $assignedScopes = @($ownerMember.scopedGrants | ForEach-Object {
        if ($_.executiveId -ne $profile.id) {
            @{ executiveId = $_.executiveId; roles = @($_.roles) }
        }
    })
    $assignedScopes += @{ executiveId = $profile.id; roles = @('executive', 'editor', 'approver') }
    [void](Send-Api -Path "/api/workspaces/$workspace/members/$owner" -Method PUT -Body @{
        expectedVersion = $ownerMember.version
        roles = @($ownerMember.roles | Where-Object { $_ -eq 'admin' })
        executiveIds = @()
        scopedGrants = $assignedScopes
    })
    Sign-In -Persona $owner
    $profile = @((Send-Api -Path "/api/workspaces/$workspace/executives").data |
        Where-Object { $_.id -eq $profile.id })[0]
    Assert-That -Condition ($profile.capabilities.manageKnowledge -and $profile.capabilities.draft -and $profile.capabilities.approve) -Message 'Explicit membership grants make the new profile usable end to end.'
    $scope = "/api/workspaces/$workspace/executives/$($profile.id)"
    $quote = 'I learned that reliable improvements begin with small measurable experiments.'
    $privateCanary = "PRIVATE-$run-DO-NOT-EXPORT"
    $privateText = "$privateCanary Unannounced internal figures. $quote Confidential planning notes."
    $insight = (Send-Api -Path "$scope/insights" -Method POST -ExpectedStatus @(200, 201) -Body @{
        text = $privateText; speaker = $profile.name; context = 'Synthetic confidential interview'
        source = 'Synthetic text intake'; sourceDate = [DateTimeOffset]::UtcNow.ToString('o')
        topic = 'Operational improvement'
    }).data
    $excerpt = (Send-Api -Path "$scope/excerpts" -Method POST -ExpectedStatus @(200, 201) -Body @{
        insightId = $insight.id; insightVersion = $insight.version
        start = $privateText.IndexOf($quote, [StringComparison]::Ordinal)
        length = $quote.Length; publicContext = 'An executive view about incremental operational learning.'
    }).data
    Assert-That -Condition (-not $excerpt.cleared -and $excerpt.text -ceq $quote) -Message 'Capture defaults private and excerpt text is derived from the exact selected range.'
    $beforeClearance = (Send-Api -Path "$scope/excerpts/eligible").data
    Assert-That -Condition (@($beforeClearance | Where-Object { $_.id -eq $excerpt.id }).Count -eq 0) -Message 'Uncleared material is absent from public retrieval.'
    $excerpt = (Send-Api -Path "$scope/excerpts/$($excerpt.id)/clear" -Method POST -Body @{
        expectedVersion = $excerpt.version; reason = 'Synthetic owner explicitly clears this exact excerpt.'
    }).data
    $signal = (Send-Api -Path "$scope/signals" -Method POST -ExpectedStatus @(200, 201) -Body @{
        title = "Synthetic industry signal $run"
        summary = 'A synthetic industry report describes measured operational experiments.'
        sourceUrl = "https://example.com/synthetic/$run"; publisher = 'Synthetic Research'
        publishedAt = [DateTimeOffset]::UtcNow.ToString('o')
        supportingPassage = 'The synthetic report describes teams testing small operational experiments.'
        topic = 'Operational improvement'
    }).data
    $draft = (Send-Api -Path "$scope/drafts" -Method POST -ExpectedStatus @(200, 201) -Body @{
        title = "Synthetic evidence-backed post $run"; format = 'linkedin'
        audience = 'B2B operations leaders'; tone = 'Thoughtful'
        angle = 'Apply a first-person lesson about incremental learning.'
        excerptIds = @($excerpt.id); signalIds = @($signal.id)
    }).data
    $draftJson = ConvertTo-Json -InputObject $draft -Depth 30
    Assert-That -Condition (-not $draftJson.Contains($privateCanary) -and $draft.evidence.text -ccontains $quote) -Message 'Draft context/evidence includes the cleared excerpt but excludes its private parent.'
    Assert-That -Condition (@($draft.claims | Where-Object { $_.required -and $_.check -ne 'supported' }).Count -gt 0) -Message 'Required factual checks are not silently treated as supported.'
    $draft = (Send-Api -Path "$scope/drafts/$($draft.id)/submit" -Method POST -Body @{
        expectedVersion = $draft.version; versionId = $draft.currentVersionId; note = 'Attempt premature approval.'
    }).data
    $unresolved = Send-Api -Path "$scope/drafts/$($draft.id)/approve" -Method POST -ExpectedStatus @(409) -Body @{
        expectedVersion = $draft.version; versionId = $draft.currentVersionId; note = 'Attempt approval with unresolved evidence.'
    }
    Assert-That -Condition ($unresolved.code -eq 'unresolvedEvidence') -Message 'Approval of an in-review version is blocked by unresolved evidence, not merely by its workflow state.'
    $draft = Approve-Current -Scope $scope -Draft $draft
    $exportBody = @{
        expectedVersion = $draft.version; versionId = $draft.currentVersionId
        approvalId = $draft.approval.id
    }
    $key = [Guid]::NewGuid().ToString()
    $export = (Send-Api -Path "$scope/drafts/$($draft.id)/export" -Method POST -Body $exportBody -IdempotencyKey $key).data
    $replay = (Send-Api -Path "$scope/drafts/$($draft.id)/export" -Method POST -Body $exportBody -IdempotencyKey $key).data
    Assert-That -Condition ($export.text -ceq $draft.text -and $export.versionId -eq $draft.currentVersionId -and $export.receiptId -eq $replay.receiptId) -Message 'Export is exact current approved text and a retry returns the same receipt.'
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($export.text)) } finally { $sha.Dispose() }
    $hash = ([BitConverter]::ToString($bytes)).Replace('-', '').ToLowerInvariant()
    Assert-That -Condition ($hash -ceq $export.contentHash.ToLowerInvariant() -and $export.contentHash -ceq $draft.approval.contentHash) -Message 'Export and approval hashes bind the exact UTF-8 bytes returned.'
    $reorderedPassages = @($draft.evidence | ForEach-Object { $_.text })
    [array]::Reverse($reorderedPassages)
    $edited = (Send-Api -Path "$scope/drafts/$($draft.id)" -Method PUT -Body @{
        expectedVersion = $draft.version; versionId = $draft.currentVersionId
        text = $reorderedPassages -join "`n`n"
        revisionInstruction = 'Reorder the selected supported passages without introducing new factual material.'
    }).data
    Assert-That -Condition ($edited.currentVersionId -ne $draft.currentVersionId -and $null -eq $edited.approval -and $edited.state -ne 'approved') -Message 'Editing creates an immutable new version and removes approval eligibility.'
    [void](Send-Api -Path "$scope/drafts/$($draft.id)/export" -Method POST -Body $exportBody -IdempotencyKey $key -ExpectedStatus @(409))
    $staleApproval = Send-Api -Path "$scope/drafts/$($draft.id)/approve" -Method POST -ExpectedStatus @(409) -Body @{
        expectedVersion = $edited.version; versionId = $draft.currentVersionId; note = 'Attempt sign-off on the prior content version.'
    }
    Assert-That -Condition ($staleApproval.code -eq 'staleVersion') -Message 'A fresh row revision cannot authorize approval of an old immutable content version.'
    $draft = Approve-Current -Scope $scope -Draft $edited
    $currentExport = @{ expectedVersion = $draft.version; versionId = $draft.currentVersionId; approvalId = $draft.approval.id }
    $currentKey = [Guid]::NewGuid().ToString()
    [void](Send-Api -Path "$scope/drafts/$($draft.id)/export" -Method POST -Body $currentExport -IdempotencyKey $currentKey)
    [void](Send-Api -Path "$scope/excerpts/$($excerpt.id)/revoke" -Method POST -Body @{
        expectedVersion = $excerpt.version; reason = 'Synthetic clearance revocation check.'
    })
    [void](Send-Api -Path "$scope/drafts/$($draft.id)/export" -Method POST -Body $currentExport -IdempotencyKey $currentKey -ExpectedStatus @(409))
    $invalidated = (Send-Api -Path "$scope/drafts/$($draft.id)").data
    Assert-That -Condition ($invalidated.state -eq 'invalidated' -and $null -eq $invalidated.text -and $invalidated.contentUnavailableReason) -Message 'Revocation blocks even a replayed export and masks ineligible draft content.'

    Sign-In -Persona $editor
    $primaryScope = "/api/workspaces/$workspace/executives/$primaryExecutive"
    [void](Send-Api -Path "$primaryScope/insights" -ExpectedStatus @(403))
    [void](Send-Api -Path "/api/workspaces/$workspace/executives/30000000-0000-0000-0000-000000000002/insights" -ExpectedStatus @(404))
    [void](Send-Api -Path "$primaryScope/signals" -Method POST -CsrfOverride 'forged-token' -Body @{
        title = 'Must not be accepted'; summary = 'Synthetic denied request.'
        sourceUrl = 'https://example.com/denied'; publisher = 'Synthetic'
        publishedAt = [DateTimeOffset]::UtcNow.ToString('o')
        supportingPassage = 'A complete payload must still fail CSRF validation.'; topic = 'Synthetic'
    } -ExpectedStatus @(400, 403))
    Assert-That -Condition $true -Message 'Editor direct API calls cannot retrieve private/wrong-executive material or bypass CSRF.'

    Sign-In -Persona $admin
    [void](Send-Api -Path "$primaryScope/insights" -ExpectedStatus @(404))
    [void](Send-Api -Path "$primaryScope/signals" -Method POST -Body @{
        title = 'Admin is not an implicit editor'; summary = 'Synthetic denied request.'
        sourceUrl = 'https://example.com/denied'; publisher = 'Synthetic'
        publishedAt = [DateTimeOffset]::UtcNow.ToString('o')
        supportingPassage = 'Administrative membership does not grant editorial scope.'; topic = 'Synthetic'
    } -ExpectedStatus @(404))
    Sign-In -Persona $outsider
    [void](Send-Api -Path "/api/workspaces/$workspace/executives" -ExpectedStatus @(404))
    Assert-That -Condition $true -Message 'Admin has no implicit editorial/private privileges; foreign workspace IDs are denied.'
    Write-Output 'Synthetic SQL-backed API smoke workflow passed. This does not verify browser usability, live OIDC/providers, deployment, or every concurrency interleaving.'
} finally {
    $client.Dispose()
    $handler.Dispose()
}
