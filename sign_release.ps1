$ErrorActionPreference = 'Stop'
$path = Join-Path $PSScriptRoot 'dist\Release\SpotifySkip.exe'
$cert = Get-Item Cert:\CurrentUser\My\8DB363E5A77838186D24BA4601DCA560C516F577
if (!$cert.HasPrivateKey -or $cert.NotAfter -lt (Get-Date)) { throw 'Signing certificate unavailable or expired.' }
$signature = Set-AuthenticodeSignature -FilePath $path -Certificate $cert -HashAlgorithm SHA256
if ($signature.SignerCertificate.Thumbprint -ne $cert.Thumbprint) { throw $signature.StatusMessage }
$key = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
try {
    $bytes = [IO.File]::ReadAllBytes($path)
    $sig = $key.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    [IO.File]::WriteAllBytes("$path.sig", $sig)
} finally { $key.Dispose() }
Get-FileHash -LiteralPath $path,"$path.sig" -Algorithm SHA256
