# Local .NET HTTP fixture for the M20 HttpClient sample. Serves a few
# request shapes on loopback and waits until the stop file appears.

param(
    [Parameter(Mandatory = $true)]
    [string] $PortFile,
    [Parameter(Mandatory = $true)]
    [string] $StopFile
)

$ErrorActionPreference = "Stop"
$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$listener.Start()
$port = ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
[IO.File]::WriteAllText("$PortFile.tmp", "$port")
[IO.File]::Move("$PortFile.tmp", $PortFile)

function Read-HttpRequest($stream) {
    $buffer = New-Object byte[] 4096
    $memory = New-Object System.IO.MemoryStream
    $text = ""
    while ($text.IndexOf("`r`n`r`n") -lt 0 -and $memory.Length -lt 65536) {
        $n = $stream.Read($buffer, 0, $buffer.Length)
        if ($n -le 0) { break }
        $memory.Write($buffer, 0, $n)
        $text = [Text.Encoding]::ASCII.GetString($memory.ToArray())
    }

    $split = $text.IndexOf("`r`n`r`n")
    if ($split -lt 0) {
        return $null
    }

    $headerText = $text.Substring(0, $split)
    $lines = $headerText.Split(@("`r`n"), [StringSplitOptions]::None)
    $requestLine = $lines[0].Split(" ")
    $method = $requestLine[0]
    $path = $requestLine[1]
    $contentLength = 0
    for ($i = 1; $i -lt $lines.Length; $i++) {
        if ($lines[$i] -match '^(?i)Content-Length:\s*(\d+)\s*$') {
            $contentLength = [int]$Matches[1]
        }
    }

    $bodyBytes = New-Object System.Collections.Generic.List[byte]
    $already = $memory.Length - ($split + 4)
    if ($already -gt 0) {
        $all = $memory.ToArray()
        for ($i = 0; $i -lt $already; $i++) {
            $bodyBytes.Add($all[$split + 4 + $i])
        }
    }

    while ($bodyBytes.Count -lt $contentLength) {
        $n = $stream.Read($buffer, 0, [Math]::Min($buffer.Length, $contentLength - $bodyBytes.Count))
        if ($n -le 0) { break }
        for ($i = 0; $i -lt $n; $i++) {
            $bodyBytes.Add($buffer[$i])
        }
    }

    return @{
        Method = $method
        Path = $path
        Body = [Text.Encoding]::UTF8.GetString($bodyBytes.ToArray())
    }
}

function Write-HttpResponse($stream, $status, $reason, $headers, $bodyBytes) {
    $header = "HTTP/1.1 $status $reason`r`nConnection: close`r`n"
    foreach ($key in $headers.Keys) {
        $header += "$key`: $($headers[$key])`r`n"
    }
    $header += "`r`n"
    $headerBytes = [Text.Encoding]::ASCII.GetBytes($header)
    $stream.Write($headerBytes, 0, $headerBytes.Length)
    if ($bodyBytes -ne $null -and $bodyBytes.Length -gt 0) {
        $stream.Write($bodyBytes, 0, $bodyBytes.Length)
    }
    $stream.Flush()
}

try {
    while (-not (Test-Path -LiteralPath $StopFile)) {
        if (-not $listener.Pending()) {
            Start-Sleep -Milliseconds 10
            continue
        }

        $client = $listener.AcceptTcpClient()
        try {
            $client.ReceiveTimeout = 10000
            $client.SendTimeout = 10000
            $stream = $client.GetStream()
            $request = Read-HttpRequest $stream
            if ($request -eq $null) {
                continue
            }

            if ($request.Path -eq "/go") {
                Write-HttpResponse $stream 302 "Found" @{ Location = "/hello"; "Content-Length" = "0" } $null
                continue
            }

            if ($request.Path -eq "/redirect-post") {
                Write-HttpResponse $stream 307 "Temporary Redirect" @{ Location = "/echo"; "Content-Length" = "0" } $null
                continue
            }

            if ($request.Path -eq "/truncated") {
                Write-HttpResponse $stream 200 "OK" @{ "Content-Length" = "10" } ([Text.Encoding]::ASCII.GetBytes("short"))
                continue
            }

            if ($request.Path -eq "/ambiguous") {
                Write-HttpResponse $stream 200 "OK" @{ "Content-Length" = "5"; "Transfer-Encoding" = "chunked" } ([Text.Encoding]::ASCII.GetBytes("0`r`n`r`n"))
                continue
            }

            if ($request.Path -eq "/bad-chunk") {
                Write-HttpResponse $stream 200 "OK" @{ "Transfer-Encoding" = "chunked" } ([Text.Encoding]::ASCII.GetBytes("a`r`nshort"))
                continue
            }

            if ($request.Path -eq "/keep-open") {
                Write-HttpResponse $stream 200 "OK" @{ "Content-Length" = "2" } ([Text.Encoding]::ASCII.GetBytes("ok"))
                Start-Sleep -Milliseconds 1200
                continue
            }

            if ($request.Path -eq "/chunked") {
                $payload = [Text.Encoding]::ASCII.GetBytes("a`r`nhello-http`r`n0`r`n`r`n")
                Write-HttpResponse $stream 200 "OK" @{ "Transfer-Encoding" = "chunked"; "Content-Type" = "text/plain" } $payload
                continue
            }

            if ($request.Path -eq "/missing") {
                $payload = [Text.Encoding]::UTF8.GetBytes("missing")
                Write-HttpResponse $stream 404 "Not Found" @{ "Content-Length" = "$($payload.Length)"; "Content-Type" = "text/plain" } $payload
                continue
            }

            if (($request.Method -eq "POST" -or $request.Method -eq "PUT") -and $request.Path -eq "/echo") {
                $payload = [Text.Encoding]::UTF8.GetBytes($request.Body)
                Write-HttpResponse $stream 200 "OK" @{ "Content-Length" = "$($payload.Length)"; "Content-Type" = "text/plain" } $payload
                continue
            }

            if ($request.Method -eq "DELETE" -and $request.Path -eq "/gone") {
                Write-HttpResponse $stream 204 "No Content" @{ "Content-Length" = "0" } $null
                continue
            }

            $payload = [Text.Encoding]::UTF8.GetBytes("hello-http")
            Write-HttpResponse $stream 200 "OK" @{ "Content-Length" = "$($payload.Length)"; "Content-Type" = "text/plain" } $payload
        }
        finally {
            $client.Close()
        }
    }
}
finally {
    $listener.Stop()
}
