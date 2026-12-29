# Local HTTPS fixture for M20 samples. Starts a loopback TLS server that
# returns a fixed body, writes the bound port, and waits until the stop file
# appears.

param(
    [Parameter(Mandatory = $true)]
    [string] $PortFile,
    [Parameter(Mandatory = $true)]
    [string] $CertFile,
    [Parameter(Mandatory = $true)]
    [string] $StopFile,
    [string] $Body = "hello-https",
    [switch] $Mismatch
)

$ErrorActionPreference = "Stop"
$cert = $null
$thumbprint = $null
$subject = if ($Mismatch) { "CN=wrong.example" } else { "CN=localhost" }
$san = if ($Mismatch) { "2.5.29.17={text}DNS=wrong.example" } else { "2.5.29.17={text}DNS=localhost&DNS=127.0.0.1&IPAddress=127.0.0.1" }
$opensslSan = if ($Mismatch) { "subjectAltName=DNS:wrong.example" } else { "subjectAltName=DNS:localhost,DNS:127.0.0.1,IP:127.0.0.1" }
if ($IsWindows -or $env:OS -eq "Windows_NT") {
    $cert = New-SelfSignedCertificate -Subject $subject -TextExtension @($san) -CertStoreLocation "Cert:\CurrentUser\My" -KeyExportPolicy Exportable -NotAfter (Get-Date).AddDays(1) -HashAlgorithm SHA256
    Export-Certificate -Cert $cert -FilePath $CertFile | Out-Null
    $thumbprint = $cert.Thumbprint
}
else {
    $certPem = [IO.Path]::ChangeExtension($CertFile, ".crt.pem")
    $keyPem = [IO.Path]::ChangeExtension($CertFile, ".key.pem")
    $opensslSubject = if ($Mismatch) { "/CN=wrong.example" } else { "/CN=localhost" }
    & openssl req -x509 -newkey rsa:2048 -keyout $keyPem -out $certPem -days 1 -nodes -subj $opensslSubject -addext $opensslSan
    if ($LASTEXITCODE -ne 0) {
        throw "openssl could not create the fixture certificate."
    }

    Copy-Item -LiteralPath $certPem -Destination $CertFile
    $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::CreateFromPemFile($certPem, $keyPem)
}

$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$listener.Start()
$port = ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
[IO.File]::WriteAllText("$PortFile.tmp", [string]$port)
[IO.File]::Move("$PortFile.tmp", $PortFile)

try {
    while (-not (Test-Path -LiteralPath $StopFile)) {
        if (-not $listener.Pending()) {
            Start-Sleep -Milliseconds 20
            continue
        }

        $client = $listener.AcceptTcpClient()
        try {
            $client.ReceiveTimeout = 10000
            $client.SendTimeout = 10000
            $stream = $client.GetStream()
            $ssl = [System.Net.Security.SslStream]::new($stream, $false)
            $ssl.AuthenticateAsServer($cert, $false, $false)
            $buffer = New-Object byte[] 4096
            $read = 0
            $text = ""
            while ($text.IndexOf("`r`n`r`n") -lt 0 -and $read -lt 65536) {
                $n = $ssl.Read($buffer, 0, $buffer.Length)
                if ($n -le 0) { break }
                $read += $n
                $text += [Text.Encoding]::ASCII.GetString($buffer, 0, $n)
            }

            $payload = [Text.Encoding]::UTF8.GetBytes($Body)
            $header = "HTTP/1.1 200 OK`r`nContent-Length: $($payload.Length)`r`nConnection: close`r`nContent-Type: text/plain`r`n`r`n"
            $headerBytes = [Text.Encoding]::ASCII.GetBytes($header)
            $ssl.Write($headerBytes, 0, $headerBytes.Length)
            $ssl.Write($payload, 0, $payload.Length)
            $ssl.Flush()
            $ssl.ShutdownAsync().GetAwaiter().GetResult()
            $ssl.Dispose()
        }
        catch {
        }
        finally {
            $client.Close()
        }
    }
}
finally {
    $listener.Stop()
    if ($thumbprint) {
        Remove-Item -LiteralPath ("Cert:\CurrentUser\My\" + $thumbprint) -ErrorAction SilentlyContinue
    }
}
