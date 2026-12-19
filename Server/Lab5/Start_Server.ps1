param(
    [ValidateRange(1,65535)][int]$Port = 8765,
    [string]$PythonExe = $env:LAB5_PYTHON
)
$ErrorActionPreference = 'Stop'
$baseUrl = "http://127.0.0.1:$Port"

function Test-Lab5Health {
    try {
        $request = [System.Net.HttpWebRequest]::Create("$baseUrl/health")
        $request.Proxy = $null
        $request.Timeout = 1200
        $request.ReadWriteTimeout = 1200
        $response = $request.GetResponse()
        try {
            $reader = [System.IO.StreamReader]::new($response.GetResponseStream())
            try { $health = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
            return $health.service -eq 'lab5' -and $health.status -eq 'ok' -and $health.apiVersion -eq 1
        } finally { $response.Dispose() }
    } catch { return $false }
}

function Test-PortOccupied {
    $client = [System.Net.Sockets.TcpClient]::new()
    try {
        $pending = $client.ConnectAsync('127.0.0.1', $Port)
        return $pending.Wait(1200) -and $client.Connected
    } catch { return $false } finally { $client.Dispose() }
}

function Find-Python {
    $candidates = @()
    if ($PythonExe) {
        if (-not (Test-Path -LiteralPath $PythonExe -PathType Leaf)) {
            throw "Python executable was not found: $PythonExe"
        }
        $candidates += @{ Exe = (Resolve-Path -LiteralPath $PythonExe).Path; Prefix = @() }
    } else {
        foreach ($name in @('py', 'python')) {
            $command = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($command -and $command.Source -notmatch '\\Microsoft\\WindowsApps\\') {
                $prefix = @()
                if ($name -eq 'py') { $prefix = @('-3') }
                $candidates += @{ Exe = $command.Source; Prefix = $prefix }
            }
        }
    }
    foreach ($candidate in $candidates) {
        try {
            $prefix = $candidate.Prefix
            $null = & $candidate.Exe @prefix -c 'import sys; sys.exit(0 if sys.version_info >= (3,9) else 1)' 2>$null
            if ($LASTEXITCODE -eq 0) { return $candidate }
        } catch { }
    }
    throw 'Python 3.9+ was not found. Install Python in PATH, or specify its executable with -PythonExe or LAB5_PYTHON.'
}

try {
    if (Test-Lab5Health) { Write-Output "Lab 5 server is ready: $baseUrl (existing instance)."; exit 0 }
    if (Test-PortOccupied) { throw "Port $Port is occupied by another service. No process was stopped. Choose another port manually." }
    $python = Find-Python
    $script = Join-Path $PSScriptRoot 'lab5_server.py'
    $data = Join-Path $PSScriptRoot 'data\sessions.jsonl'
    $logs = Join-Path $PSScriptRoot 'logs'
    $null = New-Item -ItemType Directory -Path $logs -Force
    $launchTag = [Guid]::NewGuid().ToString('N')
    $stdout = Join-Path $logs ("server-$launchTag.log")
    $arguments = (@($python.Prefix) + @('-u', ('"' + $script + '"'), '--port', "$Port", '--data-file', ('"' + $data + '"'), '--log-file', ('"' + $stdout + '"'))) -join ' '
    $process = Start-Process -FilePath $python.Exe -ArgumentList $arguments -WorkingDirectory $PSScriptRoot -WindowStyle Hidden -PassThru
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        if (Test-Lab5Health) { Write-Output "Lab 5 server is ready: $baseUrl. PID: $($process.Id). Sessions: $data"; exit 0 }
        if ($process.HasExited) { throw "Server exited. See $stdout" }
        Start-Sleep -Milliseconds 200
    }
    throw "Server health check timed out. See $stdout. No process was stopped."
} catch {
    Write-Error $_
    exit 1
}
