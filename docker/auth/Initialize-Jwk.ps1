#Requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$path = Join-Path $root '.env.auth'
if (Test-Path -LiteralPath $path) {
    # Migrate the earlier shared-secret setup without rotating its signing JWK.
    $content = [System.IO.File]::ReadAllText($path)
    $updated = [regex]::Replace($content, '(?m)^GOTRUE_JWT_SECRET=.*\r?\n?', '')
    if ($updated -ne $content) {
        [System.IO.File]::WriteAllText($path, $updated, [System.Text.UTF8Encoding]::new($false))
    }
    'Signing key file already exists; leaving it unchanged.'
    return
}

function ConvertTo-Base64Url([byte[]] $Bytes) {
    [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

$key = [System.Security.Cryptography.ECDsa]::Create(
    [System.Security.Cryptography.ECCurve+NamedCurves]::nistP256)
try {
    $parameters = $key.ExportParameters($true)
    $jwk = [ordered]@{
        kty = 'EC'
        crv = 'P-256'
        alg = 'ES256'
        use = 'sig'
        kid = [Guid]::NewGuid().ToString()
        key_ops = @('sign')
        x = ConvertTo-Base64Url $parameters.Q.X
        y = ConvertTo-Base64Url $parameters.Q.Y
        d = ConvertTo-Base64Url $parameters.D
    }
    # GoTrue expects an array of JWKs, not a { "keys": [...] } wrapper.
    $keys = ConvertTo-Json -InputObject @($jwk) -Depth 4 -Compress
    $content = "GOTRUE_JWT_KEYS='$keys'`n"

    # CreateNew prevents accidental replacement, including concurrent runs.
    $stream = [System.IO.File]::Open($path, [System.IO.FileMode]::CreateNew,
        [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
    try {
        $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($content)
        $stream.Write($bytes, 0, $bytes.Length)
    }
    finally {
        $stream.Dispose()
    }
}
finally {
    $key.Dispose()
}

'Created .env.auth with a unique ES256 signing key. Keep this file private and backed up.'
