# Local .NET HTTP, TCP and UDP fixture for M20 interoperability samples.

param(
    [Parameter(Mandatory = $true)]
    [string] $PortsFile,
    [Parameter(Mandatory = $true)]
    [string] $StopFile
)

$ErrorActionPreference = "Stop"

$http = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$http.Start()
$httpPort = ([System.Net.IPEndPoint]$http.LocalEndpoint).Port

$tcp = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$tcp.Start()
$tcpPort = ([System.Net.IPEndPoint]$tcp.LocalEndpoint).Port

$udp = [System.Net.Sockets.UdpClient]::new([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, 0))
$udpPort = ([System.Net.IPEndPoint]$udp.Client.LocalEndPoint).Port

[IO.File]::WriteAllText("$PortsFile.tmp", "http=$httpPort`ntcp=$tcpPort`nudp=$udpPort`n")
[IO.File]::Move("$PortsFile.tmp", $PortsFile)

try {
    while (-not (Test-Path -LiteralPath $StopFile)) {
        if ($http.Pending()) {
            $client = $http.AcceptTcpClient()
            try {
                $client.ReceiveTimeout = 5000
                $client.SendTimeout = 5000
                $stream = $client.GetStream()
                $buffer = New-Object byte[] 4096
                $text = ""
                while ($text.IndexOf("`r`n`r`n") -lt 0 -and $text.Length -lt 65536) {
                    $n = $stream.Read($buffer, 0, $buffer.Length)
                    if ($n -le 0) { break }
                    $text += [Text.Encoding]::ASCII.GetString($buffer, 0, $n)
                }

                $payload = [Text.Encoding]::UTF8.GetBytes("hello-from-dotnet")
                $header = "HTTP/1.1 200 OK`r`nContent-Length: $($payload.Length)`r`nConnection: close`r`nContent-Type: text/plain`r`n`r`n"
                $headerBytes = [Text.Encoding]::ASCII.GetBytes($header)
                $stream.Write($headerBytes, 0, $headerBytes.Length)
                $stream.Write($payload, 0, $payload.Length)
                $stream.Flush()
            }
            finally {
                $client.Close()
            }
        }

        if ($tcp.Pending()) {
            $client = $tcp.AcceptTcpClient()
            try {
                $client.ReceiveTimeout = 5000
                $client.SendTimeout = 5000
                $stream = $client.GetStream()
                $buffer = New-Object byte[] 32
                $read = 0
                while ($read -lt 9) {
                    $count = $stream.Read($buffer, $read, 9 - $read)
                    if ($count -eq 0) { break }
                    $read += $count
                }
                if ($read -eq 9) { $stream.Write($buffer, 0, $read) }
            }
            finally {
                $client.Close()
            }
        }

        if ($udp.Available -gt 0) {
            $remote = [System.Net.IPEndPoint]::new([System.Net.IPAddress]::Any, 0)
            $datagram = $udp.Receive([ref]$remote)
            [void]$udp.Send($datagram, $datagram.Length, $remote)
        }

        Start-Sleep -Milliseconds 10
    }
}
finally {
    $http.Stop()
    $tcp.Stop()
    $udp.Close()
}
