$ErrorActionPreference = 'Stop'

function Invoke-ControlTime($Command, $Password, $Settings, $Delay = 0, $BeforeBody = 0, $Extra = 0, $NewPassword = $null, $Idle = $false) {
    $rights = [System.IO.Pipes.PipeAccessRights]'ReadWrite, ReadPermissions, Synchronize'
    $request = @{ Command = $Command; Password = $Password; Settings = $Settings; ExtraMinutes = $Extra; NewPassword = $NewPassword; Idle = $Idle } |
        ConvertTo-Json -Depth 6 -Compress
    $request = [Text.Encoding]::UTF8.GetBytes($request)
    $timeout = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(30))
    $pipe = [System.IO.Pipes.NamedPipeClientStream]::new(
        '.', 'ControlTime.Parent.v2', $rights,
        [System.IO.Pipes.PipeOptions]::Asynchronous,
        [System.Security.Principal.TokenImpersonationLevel]::Anonymous,
        [System.IO.HandleInheritability]::None)

    try {
        $pipe.ConnectAsync($timeout.Token).GetAwaiter().GetResult()
        $acl = [System.IO.Pipes.PipesAclExtensions]::GetAccessControl($pipe)
        if ($acl.GetOwner([System.Security.Principal.SecurityIdentifier]).Value -ne 'S-1-5-18') {
            throw 'The pipe is not owned by LocalSystem'
        }

        $header = [BitConverter]::GetBytes([int]$request.Length)
        $pipe.Write($header, 0, $header.Length)
        if ($BeforeBody) { Start-Sleep -Milliseconds $BeforeBody }
        $pipe.Write($request, 0, $request.Length)
        Start-Sleep -Milliseconds $Delay
        $pipe.ReadExactlyAsync($header, 0, $header.Length, $timeout.Token).AsTask().GetAwaiter().GetResult()
        $length = [BitConverter]::ToInt32($header, 0)
        if ($length -lt 1 -or $length -gt 65536) { throw "Invalid response size: $length" }
        $reply = [byte[]]::new($length)
        $pipe.ReadExactlyAsync($reply, 0, $reply.Length, $timeout.Token).AsTask().GetAwaiter().GetResult()
        return [Text.Encoding]::UTF8.GetString($reply) | ConvertFrom-Json
    } finally {
        $pipe.Dispose()
        $timeout.Dispose()
    }
}

try {
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        $status = Invoke-ControlTime -Command status -Delay 300
        if ($status.Configured -ne $false -or $status.Error -or $status.Message -ne 'Задайте отдельный пароль родителя.') {
            throw "Expected setup prompt before configuration: $($status.Message) $($status.Error)"
        }
    }

    # Create the same protected on-disk profile as the setup dialog on this disposable runner.
    $installPath = Join-Path $env:ProgramFiles 'ControlTime'
    $privatePath = Join-Path $installPath 'private'
    New-Item -ItemType Directory -Path $privatePath | Out-Null
    $acl = [System.Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($sid in 'S-1-5-18', 'S-1-5-32-544') {
        $rule = [System.Security.AccessControl.FileSystemAccessRule]::new(
            [System.Security.Principal.SecurityIdentifier]::new($sid),
            'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
        $acl.AddAccessRule($rule)
    }
    Set-Acl -Path $privatePath -AclObject $acl
    $password = [Guid]::NewGuid().ToString()
    $salt = [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(16)
    $hash = [System.Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2(
        $password, $salt, 600000, [System.Security.Cryptography.HashAlgorithmName]::SHA256, 32)
    $settings = @{
        Sessions = @(@{ UseMinutes = 60; BreakMinutes = 180 }, @{ UseMinutes = 60; BreakMinutes = 0 })
        QuietHours = @()
        ResetRequest = [Guid]::Empty.ToString()
        TimeZoneId = 'UTC'
    }
    $profile = @{
        Settings = $settings
        Password = @{ Salt = [Convert]::ToBase64String($salt); Hash = [Convert]::ToBase64String($hash) }
    }
    $profilePath = Join-Path $privatePath 'profile.json'
    $profile | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $profilePath -Encoding utf8NoBOM

    $usagePath = Join-Path $installPath 'usage.json'
    for ($attempt = 1; $attempt -le 10; $attempt++) {
        $status = Invoke-ControlTime -Command status
        if ($status.Configured -and $status.Settings -and (Test-Path $usagePath)) { break }
        Start-Sleep -Milliseconds 300
    }
    if (-not $status.Configured -or $status.Error -or $status.Blocked -or
        $status.Settings.Sessions[0].UseMinutes -ne 60 -or -not (Test-Path $usagePath)) {
        throw "Settings or accounting not available after setup: $($status.Message) $($status.Error)"
    }

    $status = Invoke-ControlTime -Command dashboard
    if ($status.Error -or $status.Settings.PasswordSeconds -ne 30) {
        throw 'Dashboard failed to load a legacy profile with the default timeout'
    }
    $status = Invoke-ControlTime -Command parent -Password $password
    if (-not $status.ParentMode -or $status.Error) {
        throw "Parent mode unavailable: $($status.Message) $($status.Error)"
    }
    $secondId = [Guid]::NewGuid().ToString()
    $settings.Scenarios = @(
        @{ Id = [Guid]::Empty.ToString(); Name = 'Original'; Sessions = $settings.Sessions },
        @{ Id = $secondId; Name = 'Weekend'; Sessions = @(@{ UseMinutes = 45; BreakMinutes = 0 }) }
    )
    $settings.ActiveScenarioId = $secondId
    $settings.ShutDownOnLimit = $false
    $settings.DailyShutdownMinute = 1320
    $settings.PasswordSeconds = 73
    $status = Invoke-ControlTime -Command save -Password $password -Settings $settings
    if ($status.Error -or $status.Settings.Sessions[0].UseMinutes -ne 45) {
        throw "Active scenario not applied: $($status.Message) $($status.Error)"
    }
    $saved = Get-Content -Raw -LiteralPath $profilePath | ConvertFrom-Json
    if ($saved.Settings.Scenarios.Count -ne 2 -or $saved.Settings.ActiveScenarioId -ne $secondId -or
        $saved.Settings.Sessions[0].UseMinutes -ne 45 -or $saved.Settings.ShutDownOnLimit -or
        $saved.Settings.DailyShutdownMinute -ne 1320 -or $saved.Settings.PasswordSeconds -ne 73 -or $saved.Settings.ResetRequest -eq [Guid]::Empty.ToString()) {
        throw 'Scenarios, reset or shutdown preferences were not persisted'
    }
    $revision = $saved.Settings.ResetRequest
    $settings.Scenarios[1].Name = 'Weekend renamed'
    $status = Invoke-ControlTime -Command save -Password $password -Settings $settings
    if ($status.Error -or $status.Settings.ResetRequest -ne $revision) {
        throw 'Renaming the active scenario should keep daily progress'
    }

    # Change to a four-character parent password on the disposable test machine.
    Stop-Service ControlTime
    $password = 'й0Я4'
    $hash = [System.Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2(
        $password, $salt, 600000, [System.Security.Cryptography.HashAlgorithmName]::SHA256, 32)
    $saved.Password.Hash = [Convert]::ToBase64String($hash)
    $saved.Settings.DailyShutdownMinute = $null
    $saved | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $profilePath -Encoding utf8NoBOM
    Start-Service ControlTime
    $settings.Remove('DailyShutdownMinute')
    $settings.Scenarios[1].DailyMinutes = 90
    $wrong = Invoke-ControlTime -Command save -Password '1234' -Settings $settings
    if ($wrong.Error -ne 'Неверный родительский пароль.') { throw "Expected password error, got $($wrong.Error)" }
    Start-Sleep -Milliseconds 2200
    # Delays before and after the command exceed the old shared two-second timeout.
    $status = Invoke-ControlTime -Command save -Password $password -Settings $settings -BeforeBody 2400 -Delay 3200
    if ($status.Error -or $status.Settings.Scenarios[1].DailyMinutes -ne 90 -or
        $status.Settings.ResetRequest -eq $revision -or $status.Settings.Sessions.Count -ne 0) {
        throw "Daily budget not saved with a four-character password: $($status.Error)"
    }
    $revision = $status.Settings.ResetRequest
    Restart-Service ControlTime
    for ($i = 0; $i -lt 10; $i++) {
        $status = Invoke-ControlTime -Command dashboard
        if ($status.Timer.DurationSeconds -eq 5400) { break }
        Start-Sleep -Milliseconds 400
    }
    if ($status.Timer.DurationSeconds -ne 5400 -or $status.Timer.SecondsLeft -ge 5400 -or
        $status.Timer.SecondsLeft -lt 5350 -or $status.Blocked) { throw 'Restored daily timer is wrong' }
    $settings.Scenarios[1].DailyMinutes = 100
    $status = Invoke-ControlTime -Command save -Password $password -Settings $settings
    if ($status.Error -or $status.Settings.ResetRequest -ne $revision) { throw 'Budget edit reset usage' }

    $installed = Join-Path $installPath 'app\ControlTime.exe'
    if (Test-Path "$installed.config") {
        $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
        $check = Join-Path ([IO.Path]::GetTempPath()) "ControlTimeUi-$([Guid]::NewGuid()).exe"
        & $compiler /nologo /codepage:65001 "/out:$check" "$PSScriptRoot\Win7Ui.cs"
        if ($LASTEXITCODE -ne 0) { throw 'Win7 UI check failed to compile' }
        $password | & $check $installed
        if ($LASTEXITCODE -ne 0) { throw 'Win7 dashboard save failed' }
        $saved = Get-Content -Raw -LiteralPath $profilePath | ConvertFrom-Json
        if ($saved.Settings.Scenarios[1].DailyMinutes -ne 95 -or $saved.Settings.ResetRequest -ne $revision) {
            throw 'The dashboard did not persist the edited budget'
        }
    }

    $settings.Scenarios[1].WeekMinutes = @(80, 80, 80, 80, 80, 80, 80)
    $status = Invoke-ControlTime -Command save -Password $password -Settings $settings
    if ($status.Error -or $status.Settings.Scenarios[1].WeekMinutes.Count -ne 7) { throw 'Week not saved' }
    $status = Invoke-ControlTime -Command bonus -Password $password -Extra 15
    if ($status.Error -or $status.Timer.DurationSeconds -ne 5700 -or $status.Timer.BonusMinutes -ne 15) {
        throw "Bonus not applied: $($status.Error)"
    }
    $status = Invoke-ControlTime -Command reset -Password $password
    if ($status.Error -or $status.Timer.SecondsLeft -ne 4800 -or $status.Timer.BonusMinutes -ne 0) {
        throw 'Reset did not restore the weekly budget'
    }
    $status = Invoke-ControlTime -Command dashboard -Idle $true
    Start-Sleep -Milliseconds 1300
    $status = Invoke-ControlTime -Command status
    if ($status.Idle -or -not $status.ClockText -or $status.Timer.SecondsLeft -ge 4800) {
        throw 'An unrelated pipe client paused the timer or the clock is unavailable'
    }

    $status = Invoke-ControlTime -Command password -Password $password -NewPassword '321'
    if (-not $status.Error) { throw 'Short replacement accepted' }
    $status = Invoke-ControlTime -Command password -Password $password -NewPassword '7531'
    if ($status.Error) { throw "Password change failed: $($status.Error)" }
    $old = Invoke-ControlTime -Command reset -Password $password
    if ($old.Error -ne 'Неверный родительский пароль.') { throw 'Old password still valid' }
    Start-Sleep -Milliseconds 2300
    $password = '7531'

    # Simulate a fresh sign-in halfway through a break on a disposable Windows runner.
    # Only use logoff, with a five-minute deadline and immediate cleanup.
    $settings.PasswordSeconds = 300
    $settings.ActiveScenarioId = [Guid]::Empty.ToString()
    $saved = Invoke-ControlTime -Command save -Password $password -Settings $settings
    if ($saved.Error -or $saved.Settings.ShutDownOnLimit -or $saved.Settings.DailyShutdownMinute) {
        throw 'Unable to prepare the break test'
    }
    Stop-Service ControlTime
    $now = [DateTimeOffset]::UtcNow
    @{
        Day = $now.ToString('yyyy-MM-dd')
        ResetRequest = $saved.Settings.ResetRequest
        Session = 0
        UsedSeconds = 3600
        FinishedAt = $now.AddMinutes(-90).ToString('o')
    } | ConvertTo-Json | Set-Content -LiteralPath $usagePath -Encoding utf8NoBOM
    Start-Service ControlTime
    $window = Start-Process (Join-Path $installPath 'app\ControlTime.exe') -ArgumentList '--tray' -PassThru
    try {
        for ($i = 0; $i -lt 40; $i++) {
            Start-Sleep -Milliseconds 300
            $window.Refresh()
            if ($window.HasExited) { throw 'The dashboard exited during a break' }
            if ($window.MainWindowHandle -ne 0 -and $i -ge 5) { break }
        }
        $status = Invoke-ControlTime -Command status
        if (-not $status.Blocked -or $status.Timer.Restriction -ne 1 -or
            $status.Timer.EnforcementSeconds -lt 270 -or $status.Timer.EnforcementSeconds -gt 300 -or
            $status.Timer.SecondsLeft -gt 5400 -or $status.Timer.SecondsLeft -lt 5300 -or
            $window.MainWindowHandle -eq 0) {
            throw "Expected a visible dashboard during the restored break. $($status.Message)"
        }
        $status = Invoke-ControlTime -Command parent -Password $password
        if (-not $status.ParentMode -or $status.Blocked) { throw 'Password did not cancel the countdown' }
    } finally {
        Stop-Service ControlTime
        if (-not $window.HasExited) { Stop-Process -Id $window.Id -Force }
        $window.Dispose()
    }
} catch {
    Write-Host "::error::$($_.Exception.GetBaseException().Message)"
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'ControlTime' } -MaxEvents 3 -ErrorAction SilentlyContinue |
        ForEach-Object { Write-Host "::notice::$($_.Message)" }
    exit 1
}
