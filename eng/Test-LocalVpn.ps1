#requires -Version 7.5
<#
.SYNOPSIS
Runs two local Windows VPNs for manually testing Reconnect VPN in Command Palette.
.DESCRIPTION
Start connects two current-user, split-tunnel profiles to separate SoftEther servers in Debian WSL 2.
Drop ends a session at its server. Connect restores it. Stop removes the profiles and servers.
If Windows asks for credentials, use the username cmdpal. Password returns the generated test password.
.EXAMPLE
.\eng\Test-LocalVpn.ps1 Start
.EXAMPLE
.\eng\Test-LocalVpn.ps1 Drop A
#>
[CmdletBinding()]
param(
    [Parameter(Position=0)]
    [ValidateSet('Start', 'Status', 'Drop', 'Connect', 'Password', 'Stop')]
    [string] $Action = 'Start',
    [Parameter(Position=1)]
    [ValidateSet('A', 'B')]
    [string] $Vpn
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if (($Action -in 'Drop','Connect') -ne [bool]$Vpn) { throw 'Specify A or B with Drop or Connect only.' }
if ($Vpn) { $Vpn = $Vpn.ToUpperInvariant() }

$names = @{ A = 'System Center Test VPN A'; B = 'System Center Test VPN B' }
$gateways = @{ A = '198.18.241.1'; B = '198.18.242.1' }
$stateDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'JPSoftworks/SystemCenterExtension'
$statePath = Join-Path $stateDir 'manual-vpn.json'

function Save-State {
    $null = [IO.Directory]::CreateDirectory($stateDir)
    [IO.File]::WriteAllText("$statePath.tmp", ($state | ConvertTo-Json))
    [IO.File]::Move("$statePath.tmp", $statePath, $true)
}

function Invoke-Server([string] $Operation, [string] $Side) {
    $wslArgs = @('-d','Debian','--user','root','--exec','bash',$serverPath,$Operation,$state.Id)
    if ($Side) { $wslArgs += $Side }
    & wsl.exe @wslArgs
    if ($LASTEXITCODE -ne 0) { throw "Local VPN server operation '$Operation $Side' failed (exit $LASTEXITCODE)." }
}

function Get-TestProfile([string] $Side) {
    $entry = Get-VpnConnection -Name $names[$Side] -ErrorAction SilentlyContinue
    if ($entry -and (!$state.Profiles[$Side] -or [guid]$entry.Guid -ne [guid]$state.Profiles[$Side])) {
        throw "The VPN '$($entry.Name)' already exists and belongs to another configuration."
    }
    $entry
}

function Disconnect-TestProfile($Entry) {
    if ($Entry.ConnectionStatus -eq 'Disconnected') { return }
    $null = rasdial.exe $Entry.Name /disconnect
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        if ((Get-VpnConnection -Name $Entry.Name).ConnectionStatus -eq 'Disconnected') { return }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Windows is still disconnecting '$($Entry.Name)'."
}

function Connect-TestProfile([string] $Side) {
    $entry = Get-TestProfile $Side
    if (!$entry) { throw "The test profile for VPN $Side is missing. Run Start." }
    if ($entry.ConnectionStatus -eq 'Connected') { return }
    $password = Invoke-Server password
    $result = @(rasdial.exe $entry.Name cmdpal $password)
    if ($LASTEXITCODE -ne 0) { throw "Connecting VPN $Side failed. $($result -join ' ')" }
}

function Show-Status {
    foreach ($side in 'A','B') {
        $entry = Get-TestProfile $side
        [pscustomobject]@{
            VPN = $side
            Name = $names[$side]
            Status = if ($entry) { $entry.ConnectionStatus } else { 'Missing' }
            Gateway = $gateways[$side]
        }
    }
}

function Remove-TestLab {
    foreach ($side in 'A','B') {
        if (!$state.Profiles[$side]) { continue }
        $entry = Get-VpnConnection -Name $names[$side] -ErrorAction SilentlyContinue
        if ($entry -and [guid]$entry.Guid -eq [guid]$state.Profiles[$side]) {
            Disconnect-TestProfile $entry
            Remove-VpnConnection -Name $entry.Name -Force
        }
    }
    Invoke-Server stop
    Remove-Item -LiteralPath $statePath
}

$mutex = [Threading.Mutex]::new($false, 'Local\JPSoftworks.SystemCenter.ManualVpn')
$locked = $false
$newLab = $false
try {
    try { $locked = $mutex.WaitOne([TimeSpan]::FromMinutes(3)) } catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Another local VPN operation is still running.' }
    if (Test-Path -LiteralPath $statePath) {
        $state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json -AsHashtable
        if ($state.Id -cnotmatch '^[0-9a-f]{10}$' -or $state.Profiles -isnot [Collections.IDictionary]) {
            throw "Invalid local VPN state in '$statePath'."
        }
    } elseif ($Action -eq 'Start') {
        $state = @{ Id = [guid]::NewGuid().ToString('N').Substring(0,10); Profiles = @{} }
    } elseif ($Action -in 'Status','Stop') {
        Write-Host 'No local VPN test is set up.'
        return
    } else { throw 'Run Start before using the local VPN test.' }

    if ($Action -eq 'Status') { Show-Status; return }
    $helper = Join-Path $PSScriptRoot 'tests/local-vpn-server.sh'
    $serverPath = wsl.exe -d Debian --exec wslpath -a -u $helper
    if ($LASTEXITCODE -ne 0 -or !$serverPath) { throw 'The local VPN test needs the Debian WSL 2 distribution.' }
    switch ($Action) {
        Start {
            foreach ($side in 'A','B') {
                $null = Get-TestProfile $side
                $route = Find-NetRoute -RemoteIPAddress $gateways[$side] | Where-Object { $_.DestinationPrefix }
                if ($route -and $route.DestinationPrefix -ne '0.0.0.0/0' -and $route.InterfaceAlias -ne $names[$side]) {
                    throw "The test gateway $($gateways[$side]) is already routed through '$($route.InterfaceAlias)'."
                }
            }
            if (!(Test-Path -LiteralPath $statePath)) { Save-State; $newLab = $true }
            $addresses = @(Invoke-Server start)
            if ($addresses.Count -ne 2) { throw 'The VPN servers did not return two endpoint addresses.' }
            $endpoints = @{ A = [ipaddress]::Parse($addresses[0]); B = [ipaddress]::Parse($addresses[1]) }
            $keeper = "/var/tmp/cmdpal-vpn-$($state.Id)/server.sh"
            Start-Process -FilePath wsl.exe -ArgumentList @('-d','Debian','--user','root','--exec','bash',$keeper,'hold',$state.Id) -WindowStyle Hidden
            $psk = Invoke-Server psk
            foreach ($side in 'A','B') {
                $address = $endpoints[$side].ToString()
                $entry = Get-TestProfile $side
                if (!$entry) {
                    $entry = Add-VpnConnection -Name $names[$side] -ServerAddress $address -TunnelType L2tp -L2tpPsk $psk `
                        -AuthenticationMethod MSChapv2 -EncryptionLevel Required -SplitTunneling -RememberCredential -Force -PassThru
                    $state.Profiles[$side] = ([guid]$entry.Guid).ToString()
                    Save-State
                } elseif ($entry.ConnectionStatus -ne 'Connected' -or $entry.ServerAddress -ne $address) {
                    if ($entry.ServerAddress -ne $address) { Disconnect-TestProfile $entry }
                    Set-VpnConnection -Name $entry.Name -ServerAddress $address -L2tpPsk $psk -Force
                }
                $prefix = "$($gateways[$side])/32"
                if (!($entry.Routes | Where-Object { $_.DestinationPrefix -eq $prefix })) {
                    $null = Add-VpnConnectionRoute -ConnectionName $entry.Name -DestinationPrefix $prefix -RouteMetric 700
                }
                Connect-TestProfile $side
            }
            Show-Status
        }
        Drop {
            if (!(Get-TestProfile $Vpn)) { throw "The test profile for VPN $Vpn is missing." }
            Invoke-Server drop $Vpn
            Show-Status
        }
        Connect { Connect-TestProfile $Vpn; Show-Status }
        Password { Invoke-Server password }
        Stop { Remove-TestLab; Write-Host 'Removed both local VPN servers and their test profiles.' }
    }
} catch {
    if ($newLab) {
        try { Remove-TestLab } catch { Write-Warning "Cleanup is incomplete. Run Stop to retry. $_" }
    }
    throw
} finally {
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
