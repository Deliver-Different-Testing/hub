#requires -Version 7
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [int[]]$TenantId
)

$master = $env:PartnerDirectoryApiKey
if ([string]::IsNullOrEmpty($master)) {
    throw 'Environment variable PartnerDirectoryApiKey is not set.'
}

$hmac = [System.Security.Cryptography.HMACSHA256]::new([System.Text.Encoding]::UTF8.GetBytes($master))
try {
    foreach ($id in $TenantId) {
        $data = [System.Text.Encoding]::UTF8.GetBytes('dfrnt-tenants-api|v1|' + $id.ToString([System.Globalization.CultureInfo]::InvariantCulture))
        $key = [Convert]::ToBase64String($hmac.ComputeHash($data)).TrimEnd('=').Replace('+', '-').Replace('/', '_')
        "$id`t$key"
    }
}
finally {
    $hmac.Dispose()
}
