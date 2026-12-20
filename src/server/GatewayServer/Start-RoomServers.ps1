[CmdletBinding()]
param (
    [Parameter(Mandatory)] [string] $ServerExecutable,
    [Parameter(Mandatory)] [string] $LogDirectory
)

$ErrorActionPreference = 'Stop'
$server = (Resolve-Path -LiteralPath $ServerExecutable).Path
$logs = (New-Item -ItemType Directory -Path $LogDirectory -Force).FullName
$compose = @('-f', (Join-Path $PSScriptRoot 'compose.yaml'), '-f', (Join-Path $PSScriptRoot 'compose.rooms.yaml'))
$directory = Join-Path $PSScriptRoot 'RoomDirectory'
$output = Join-Path $logs 'directory-publish'
$settings = Get-Content -LiteralPath (Join-Path $directory 'appsettings.json') -Raw | ConvertFrom-Json
$slots = @(foreach ($route in $settings.BattleRoutes) {
    [pscustomobject]@{
        Port = $route.BattlePort
        Process = $null
        Log = $null
        StartedAt = [DateTime]::MinValue
        RetryAt = [DateTime]::MinValue
        Failures = 0
        Ready = $false
    }
})

function Schedule-Restart($slot, [string] $reason) {
    if ($null -ne $slot.Process) {
        $slot.Process.Dispose()
        $slot.Process = $null
    }
    $slot.Ready = $false
    $slot.Failures++
    $delay = [Math]::Min(30, 3 * $slot.Failures)
    $slot.RetryAt = [DateTime]::UtcNow.AddSeconds($delay)
    Write-Warning "战斗服 $($slot.Port) $reason。$delay 秒后重试。日志 $($slot.Log)"
}

function Update-BattleSlot($slot) {
    $now = [DateTime]::UtcNow
    if ($null -eq $slot.Process) {
        if ($now -lt $slot.RetryAt) {
            return
        }
        $env:DOGFIGHT_ROOM_PORT = [string] $slot.Port
        $slot.Log = Join-Path $logs "battle-$($slot.Port)-$($now.ToString('yyyyMMdd-HHmmssfff')).log"
        $arguments = @('-dogfightServer', '-batchmode', '-nographics', '-logFile', ('"{0}"' -f $slot.Log))
        try {
            $slot.Process = Start-Process -FilePath $server -WorkingDirectory (Split-Path -Parent $server) -ArgumentList $arguments -WindowStyle Hidden -PassThru
            $slot.StartedAt = $now
        }
        catch {
            Schedule-Restart $slot "启动失败 $($_.Exception.Message)"
        }
        return
    }

    $slot.Process.Refresh()
    if ($slot.Process.HasExited) {
        Schedule-Restart $slot "已退出（$($slot.Process.ExitCode)）"
        return
    }
    if ($slot.Ready) {
        if ($now -ge $slot.StartedAt.AddSeconds(60)) {
            $slot.Failures = 0
        }
        return
    }

    try {
        $status = Invoke-RestMethod "http://127.0.0.1:$($slot.Port)/rooms" -TimeoutSec 1
        if ($status.processId -eq $slot.Process.Id -and $status.instanceId -and
            $status.rooms.Count -eq 1 -and $status.rooms[0].stage -eq 'lobby') {
            $slot.Ready = $true
            Write-Host "战斗服 $($slot.Port) 已就绪（PID $($slot.Process.Id)）。"
            return
        }
    }
    catch {
        # The process may still be loading the lobby.
    }
    if ($now -ge $slot.StartedAt.AddSeconds(45)) {
        try {
            Stop-Process -InputObject $slot.Process
            Schedule-Restart $slot '未在 45 秒内就绪'
        }
        catch {
            Write-Warning "战斗服 $($slot.Port) 未就绪且无法停止。$($_.Exception.Message)"
        }
    }
}

# 同一个 Compose 项目只允许一个监控脚本，防止旧窗口退出时停掉新一轮测试。
$created = $false
$owner = [System.Threading.Mutex]::new($false, 'Local\dogfight-gateway-room-servers', [ref] $created)
if (!$created) {
    $owner.Dispose()
    throw '多房间开服脚本已在运行。请先在原窗口按 Ctrl+C，等停服完成再启动。'
}
$gatewayStarted = $false
$savedEnvironment = @{}
foreach ($name in 'TMP', 'TEMP', 'DOGFIGHT_ROOM_KEY', 'DOGFIGHT_ROOM_PORT',
    'DOTNET_CLI_HOME', 'DOTNET_GENERATE_ASPNET_CERTIFICATE', 'DOTNET_CLI_TELEMETRY_OPTOUT') {
    $savedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
}
$env:TMP = $logs
$env:TEMP = $logs
$env:DOTNET_CLI_HOME = $logs
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try {
    $bytes = New-Object byte[] 32
    $random.GetBytes($bytes)
    $env:DOGFIGHT_ROOM_KEY = [Convert]::ToBase64String($bytes)
    dotnet publish (Join-Path $directory 'RoomDirectory.csproj') -c Release -p:UseAppHost=false --output $output
    if ($LASTEXITCODE -ne 0) {
        throw 'Building the room directory failed.'
    }
    docker build -f (Join-Path $directory 'Dockerfile') -t dogfight-room-directory:local $output
    if ($LASTEXITCODE -ne 0) {
        throw 'Building the room directory image failed.'
    }
    docker compose @compose up -d
    if ($LASTEXITCODE -ne 0) {
        throw 'Starting the room gateway failed.'
    }

    $gatewayStarted = $true
    Write-Host '正在启动独立战斗服。退出客户端后仍会开服。测试结束请在此窗口按 Ctrl+C，停止战斗服、网关和房间目录。'
    Write-Host "战斗服使用的 EXE：$server"
    while ($true) {
        if (!(Test-Path -LiteralPath $server -PathType Leaf)) {
            throw "战斗服 EXE 已不存在，停止重试。请重新打包或传入正确路径：$server"
        }
        foreach ($slot in $slots) {
            Update-BattleSlot $slot
        }
        Start-Sleep -Milliseconds 500
    }
}
finally {
    $random.Dispose()
    foreach ($slot in $slots) {
        if ($null -ne $slot.Process) {
            if (!$slot.Process.HasExited) {
                Stop-Process -InputObject $slot.Process -ErrorAction SilentlyContinue
                if (!$slot.Process.WaitForExit(5000)) {
                    Write-Warning "战斗服 $($slot.Port)（PID $($slot.Process.Id)）仍未退出。"
                }
            }
            $slot.Process.Dispose()
        }
    }
    try {
        if ($gatewayStarted) {
            docker compose @compose stop gateway room-directory
            if ($LASTEXITCODE -ne 0) {
                Write-Warning '网关或房间目录未正常停止，请在 Docker Desktop 检查 dogfight-gateway 项目。'
            }
        }
    }
    finally {
        foreach ($name in $savedEnvironment.Keys) {
            [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name])
        }
        $owner.Dispose()
    }
}
