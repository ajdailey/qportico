# Starts and removes an OpenSSH server for WindowsServerTests, in Windows PowerShell as an administrator:
#
#   windows-server.ps1 start  FOLDER ACCOUNT   ACCOUNT, as whoami prints it, runs the tests
#   windows-server.ps1 remove FOLDER
#
# The server listens on 127.0.0.1 only. Its service, configuration, host key and account are its own, all with the name
# qportico-test. It makes no firewall rule and changes no other server and no other account.
#Requires -RunAsAdministrator
#Requires -PSEdition Desktop
param(
    [Parameter(Mandatory)][ValidateSet('start', 'remove')][string]$Action,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z]:\\[^"]*[^"\\]$')][string]$Folder,
    [string]$Account
)
$ErrorActionPreference = 'Stop'
$name = 'qportico-test'
$sshd = "$env:SystemRoot\System32\OpenSSH\sshd.exe"
$keygen = "$env:SystemRoot\System32\OpenSSH\ssh-keygen.exe"
$shared = "$env:ProgramData\ssh"   # Belongs to an installed server. Ours makes it when it is missing.
$marker = "$Folder\made-by-windows-server"

function Run([string]$program) {
    & $program @args
    if ($LASTEXITCODE -ne 0) { throw "$program ended with $LASTEXITCODE" }
}

if ($Action -eq 'remove') {
    if (Get-Service $name -ErrorAction SilentlyContinue) {
        Stop-Service $name -Force
        Run sc.exe delete $name
    }
    $user = Get-LocalUser $name -ErrorAction SilentlyContinue
    if ($user) {
        Disable-LocalUser $name
        Get-Process -IncludeUserName | Where-Object UserName -eq "$env:COMPUTERNAME\$name" | Stop-Process -Force
    }
    if (Test-Path $marker) {
        $isOurs = (Get-Content $marker) -eq 'shared' -and -not (Test-Path "$shared\sshd_config")
        if ($isOurs -and (Test-Path $shared)) { Remove-Item $shared -Recurse -Force }
        Remove-Item $Folder -Recurse -Force
    }
    if ($user) {
        # Windows lets go of the profile a moment after its last process.
        $profiles = { Get-CimInstance Win32_UserProfile -Filter "SID='$($user.SID)'" }
        for ($i = 0; $i -lt 60 -and (& $profiles | Where-Object Loaded); $i++) { Start-Sleep -Milliseconds 500 }
        # The account stays while its profile does: the next run finds the profile by the account.
        try { & $profiles | Remove-CimInstance }
        catch { throw "Windows still holds the profile of $name. Restart Windows, then run remove again. The account is disabled, all else is removed. $_" }
        Remove-LocalUser $name
    }
    'Removed.'
    return
}

if (-not $Account) { throw 'Name the account that runs the tests.' }
if (-not (Test-Path $sshd)) { throw "There is no $sshd. Install the OpenSSH server of Windows first." }
if (Test-Path $Folder) { throw "$Folder exists. Name a new folder." }
if (Get-LocalUser $name -ErrorAction SilentlyContinue) { throw "The account $name exists. Run remove first." }
$shell = (Get-ItemProperty HKLM:\SOFTWARE\OpenSSH -ErrorAction SilentlyContinue).DefaultShell
if ($shell -and $shell -notlike '*\cmd.exe') { throw "The tests need cmd as the default shell, not $shell." }

# For the system (S-1-5-18) and administrators (S-1-5-32-544) only, until the tests' accounts get their part below.
$null = New-Item -ItemType Directory $Folder
Run icacls.exe $Folder /inheritance:r /grant '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' /q
Set-Content $marker $(if (Test-Path $shared) { 'own' } else { 'shared' })
$null = New-Item -ItemType Directory "$Folder\server", "$Folder\client"

# A user without other rights, with a random password. It expires in case nobody runs remove.
$bytes = New-Object byte[] 24
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$password = [Convert]::ToBase64String($bytes) + 'aA1!'
$secret = ConvertTo-SecureString $password -AsPlainText -Force
$user = New-LocalUser $name -Password $secret -AccountExpires (Get-Date).AddDays(2) -Description 'Tests of QPortico'
Add-LocalGroupMember -SID S-1-5-32-545 -Member $name

$listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback, 0)
$listener.Start()
$port = $listener.LocalEndpoint.Port
$listener.Stop()

# Windows PowerShell drops an empty argument. Two quotation marks arrive as one.
Run $keygen -q -t ed25519 -N '""' -C mock -f "$Folder\server\host"
Run $keygen -q -t ed25519 -N '""' -C mock -f "$Folder\client\key"
Copy-Item "$Folder\client\key.pub" "$Folder\server\authorized_keys"
[IO.File]::WriteAllText("$Folder\client\password", $password)
[IO.File]::WriteAllText("$Folder\client\port", "$port")
$path = $Folder.Replace('\', '/')
$lines = "Port $port", 'ListenAddress 127.0.0.1', "HostKey `"$path/server/host`"", "AllowUsers $name",
    "AuthorizedKeysFile `"$path/server/authorized_keys`"", 'PidFile none', 'RekeyLimit 5M'
# From 9.8 on, a connection that broke off slows down the next ones from its address.
if ((Get-Item $sshd).VersionInfo.FileVersionRaw -ge [version]'9.8') { $lines += 'PerSourcePenalties no' }
[IO.File]::WriteAllLines("$Folder\server\sshd_config", [string[]]$lines)

# The server refuses keys that others can read or own. The test user reads its public key, ACCOUNT the client's folder.
Run icacls.exe $Folder /grant "*$($user.SID):(RX)" "${Account}:(RX)" /q
Run icacls.exe "$Folder\server" /grant "*$($user.SID):(RX)" /q
Run icacls.exe "$Folder\client" /grant "${Account}:(OI)(CI)RX" /q
Run icacls.exe $Folder /setowner '*S-1-5-32-544' /t /q
Run icacls.exe "$Folder\server\*" /reset /q
Run icacls.exe "$Folder\client\*" /reset /q
Run icacls.exe "$Folder\server\authorized_keys" /grant "*$($user.SID):R" /q

Run $sshd -t -f "$Folder\server\sshd_config"
$null = New-Service $name -StartupType Manual -BinaryPathName "`"$sshd`" -f `"$Folder\server\sshd_config`""
Start-Service $name
"Ready at 127.0.0.1:$port. For the tests: `$env:QPORTICO_WINDOWS_SSHD = '$Folder\client'"
