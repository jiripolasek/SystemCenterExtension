#Requires -Version 7.7
param(
    [Parameter(Mandatory)]
    [string] $AssemblyPath,
    [switch] $RequireAudio,
    [switch] $TestSignInHint
)

$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $AssemblyPath).Path)
$flags = [Reflection.BindingFlags]'Public,NonPublic,Instance'
$static = [Reflection.BindingFlags]'Public,NonPublic,Static'

function Assert-Check([bool] $Passed, [string] $Name) {
    if (!$Passed) { throw "Failed: $Name" }
    Write-Output "PASS $Name"
}

foreach ($entry in @{
    'NativeMethods+Input' = 40
    'AudioDeviceManager+PropVariant' = 24
    'DisplayControls+DisplayPath' = 72
    'DisplayControls+DisplayMode' = 64
    'DisplayControls+AdvancedColor2' = 36
    'DisplayControls+ColorSetting' = 24
    'DisplayControls+TargetName' = 420
    'DisplayControls+PowerCapabilities' = 76
    'WifiProfiles+AvailableNetwork' = 628
}.GetEnumerator()) {
    $type = $assembly.GetType("JPSoftworks.SystemCenterExtension.$($entry.Key)", $true)
    Assert-Check ([Runtime.InteropServices.Marshal]::SizeOf([type]$type) -eq $entry.Value) "$($entry.Key) native size"
}

$provider = [JPSoftworks.SystemCenterExtension.SystemCenterExtensionCommandsProvider]::new()
try {
    $registrations = [ordered]@{
        ID = $provider
    }
    foreach ($id in 'Volume', 'Accessibility', 'TrayNotifications', 'Audio', 'Connectivity', 'Display', 'Power', 'SystemTools') {
        $registrations.Add($id, $provider.GetType().GetProperty("$($id)Provider",$flags).GetValue($provider))
    }
    $volumeProvider = $registrations.Volume
    $accessibilityProvider = $registrations.Accessibility
    $trayProvider = $registrations.TrayNotifications
    $audioProvider = $registrations.Audio
    $connectivityProvider = $registrations.Connectivity
    $powerProvider = $registrations.Power
    $systemToolsProvider = $registrations.SystemTools

    $systemCommands = $provider.TopLevelCommands()
    $volumeCommands = $volumeProvider.TopLevelCommands()
    $accessibilityCommands = $accessibilityProvider.TopLevelCommands()
    $trayCommands = $trayProvider.TopLevelCommands()
    $homeCommands = @($registrations.Values | ForEach-Object { $_.TopLevelCommands() })
    $commandOwners = @{}
    foreach ($owner in $registrations.Values) {
        foreach ($commandItem in $owner.TopLevelCommands()) {
            $commandOwners.Add($commandItem.Command.Id, $owner)
        }
    }
    Assert-Check (($systemCommands.Title -join '|') -ceq 'System Center|Quick controls') 'System Center owns only Home and Quick controls'
    Assert-Check (($accessibilityCommands.Title -join '|') -ceq 'Accessibility|Toggle live captions') 'Accessibility owns its page and captions'
    Assert-Check (($trayCommands.Title -join '|') -ceq 'Open notification center|Manage tray icons for the Dock...') 'Tray owns notifications and tray management'
    $volumeTitles = 'Volume up', 'Volume down', 'Set volume...', 'Toggle speaker mute', 'Set current app volume...', 'Toggle app mute'
    Assert-Check ($volumeProvider.Id -cne $provider.Id -and $volumeCommands.Count -eq $volumeTitles.Count -and
        !(Compare-Object $volumeTitles $volumeCommands.Title -CaseSensitive)) 'Volume publishes six distinct standalone commands'
    $audioCommands = $audioProvider.TopLevelCommands()
    Assert-Check ('Open volume mixer' -cin $audioCommands.Title -and 'Toggle microphone mute' -cin $audioCommands.Title -and
        !($audioCommands | Where-Object Title -cin $volumeTitles)) 'Audio devices & mixer has its own commands'
    $volumeBandId = 'com.jpsoftworks.cmdpal.systemcenter.dock.pin.page.volume.level'
    $contextualPin = $audioProvider.GetCommandItem($volumeBandId)
    Assert-Check ($contextualPin.Command.Id -ceq $volumeBandId -and
        $contextualPin.Command.GetItems()[0].Command.Id -ceq 'com.jpsoftworks.cmdpal.systemcenter.page.volume.level') 'Restore the exact-volume Dock shortcut'

    $currentCommandPrefix = 'com.jpsoftworks.cmdpal.systemcenter.'
    $unexpectedIds = @($homeCommands.Command.Id | Where-Object { !$_.StartsWith($currentCommandPrefix, [StringComparison]::Ordinal) })
    Assert-Check ($unexpectedIds.Count -eq 0) 'All published commands use the JPSoftworks ID prefix'
    $previousCommandPrefix = 'com.wizard.systemcenter.'
    $pinCases = @(
        @{ Provider = $provider; Id = 'page.home'; Type = [Microsoft.CommandPalette.Extensions.IListPage] }
        @{ Provider = $provider; Id = 'command.home'; CurrentId = 'page.home'; Type = [Microsoft.CommandPalette.Extensions.IListPage] }
        @{ Provider = $volumeProvider; Id = 'actions.raise.volume'; Type = [Microsoft.CommandPalette.Extensions.IInvokableCommand] }
        @{ Provider = $audioProvider; Id = 'page.volume.level'; Type = [Microsoft.CommandPalette.Extensions.IContentPage] }
        @{ Provider = $audioProvider; Id = 'dock.pin.page.volume.level'; Type = [Microsoft.CommandPalette.Extensions.IListPage] }
        @{ Provider = $trayProvider; Id = 'dock.shortcut.notification-area'; Type = [Microsoft.CommandPalette.Extensions.IListPage] }
        @{ Provider = $registrations.Display; Id = 'page.display.brightness'; Type = [Microsoft.CommandPalette.Extensions.IDynamicListPage] }
    )
    foreach ($case in $pinCases) {
        $savedId = $previousCommandPrefix + $case.Id
        $currentId = $currentCommandPrefix + ($case.CurrentId ?? $case.Id)
        $savedItem = $case.Provider.GetCommandItem($savedId)
        $currentItem = $case.Provider.GetCommandItem($currentId)
        Assert-Check ($savedItem.Command.Id -ceq $savedId -and $currentItem.Command.Id -ceq $currentId -and
            $savedItem.Title -ceq $currentItem.Title -and $case.Type.IsInstanceOfType($savedItem.Command)) "Restore saved pin $($case.Id) with its exact ID"
    }
    Assert-Check ($null -eq $provider.GetCommandItem($previousCommandPrefix + 'page.missing')) 'Unknown legacy IDs stay unresolved'

    $dockPinTarget = 'Microsoft.CommandPalette.DockCommandId'
    $oldVolumeBandId = $previousCommandPrefix + 'dock.pin.page.volume.level'
    $oldVolumeButton = $audioProvider.GetCommandItem($oldVolumeBandId).Command.GetItems()[0]
    Assert-Check ($oldVolumeButton.Command.Id -ceq ($currentCommandPrefix + 'page.volume.level') -and
        $oldVolumeButton.GetProperties()[$dockPinTarget] -ceq $oldVolumeBandId -and
        $contextualPin.Command.GetItems()[0].GetProperties()[$dockPinTarget] -ceq $volumeBandId) 'Legacy Dock buttons open the current command and keep their saved Dock target'

    $desktopId = 'actions.desktop.show'
    $desktopBandId = 'dock.shortcut.desktop.show'
    $oldDesktop = $registrations.Display.GetCommandItem($previousCommandPrefix + $desktopId)
    $currentDesktop = $registrations.Display.GetCommandItem($currentCommandPrefix + $desktopId)
    Assert-Check ($oldDesktop.GetProperties()[$dockPinTarget] -ceq ($previousCommandPrefix + $desktopBandId) -and
        $currentDesktop.GetProperties()[$dockPinTarget] -ceq ($currentCommandPrefix + $desktopBandId)) 'Restored Home pins retain their original Dock target'

    [xml] $manifest = Get-Content -LiteralPath "$PSScriptRoot/../src/SystemCenterExtension.Package/Package.appxmanifest" -Raw
    $appExtensions = $manifest.SelectNodes("//*[local-name()='AppExtension' and @Name='com.microsoft.commandpalette']")
    $manifestClasses = @($manifest.SelectNodes("//*[local-name()='ExeServer']/*[local-name()='Class']") | ForEach-Object { [guid]$_.Id })
    Assert-Check ($appExtensions.Count -eq 9 -and ($manifestClasses | Sort-Object -Unique).Count -eq 9) 'Nine providers are registered in one MSIX'
    $programType = $assembly.GetType('JPSoftworks.SystemCenterExtension.Program')
    foreach ($entry in $registrations.GetEnumerator()) {
        $appEntry = $appExtensions | Where-Object Id -ceq $entry.Key
        $classId = [guid]$appEntry.SelectSingleNode(".//*[local-name()='CreateInstance']").ClassId
        $expectedClass = if ($entry.Key -ceq 'ID') {
            $assembly.GetType('JPSoftworks.SystemCenterExtension.SystemCenterExtension').GUID
        } else {
            [guid]$programType.GetField("$($entry.Key)ClassId",$static).GetRawConstantValue()
        }
        Assert-Check ($classId -eq $expectedClass -and $classId -in $manifestClasses -and
            $appEntry.DisplayName -ceq $entry.Value.DisplayName) "Settings and COM registrations agree for $($entry.Key)"
    }
    $direct = 'Toggle microphone mute', 'Toggle speaker mute', 'Toggle app mute', 'Volume up', 'Volume down', 'Copy local IP address',
        'Copy public IP address',
        'Which apps are using my microphone?', 'Show desktop', 'Open Task View',
        'Test microphone', 'Share current Wi-Fi...',
        'Open Cast', 'Open Project', 'Next input language', 'Open touch keyboard', 'Open notification center',
        'Toggle airplane mode', 'Toggle camera access', 'Toggle camera access for this user', 'Toggle microphone access for this user',
        'Toggle night light', 'Toggle mobile hotspot',
        'Toggle HDR', 'Turn off displays', 'Toggle desktop icons', 'Toggle Wi-Fi',
        'Toggle live captions', 'Toggle presentation mode'
    $projectionModes = 'PC screen only', 'Duplicate displays', 'Extend displays', 'Second screen only'
    $homeMaintenance = 'Flush DNS cache', 'Clean temporary files', 'Rebuild icon and thumbnail caches',
        'Reduce memory usage', 'Reset graphics driver'
    $saverFeature = $assembly.GetType('JPSoftworks.SystemCenterExtension.EnergySaverMonitor').GetProperty('FeatureName').GetValue($null)
    $projectionCommands = @($projectionModes | ForEach-Object { "Set projection mode - $_" })
    $direct += $projectionCommands + $saverFeature + $homeMaintenance
    $direct += @($homeCommands | Where-Object { $_.Title -clike 'Set power mode - *' -or $_.Title -clike 'Eject USB drive - *' } | ForEach-Object Title)
    $destinations = @{
        'System Center' = 'page.home'
        'Quick controls' = 'page.quick.controls'
        'System' = 'page.system'
        'Eject USB drive...' = 'page.usb.eject'
        'Accessibility' = 'page.accessibility'
        'Set volume...' = 'page.volume.level'
        'Set current app volume...' = 'page.volume.app'
        'Open volume mixer' = 'page.audio.mixer'
        'Switch audio output...' = 'page.audio.output'
        'Switch microphone...' = 'page.audio.input'
        'Set display brightness...' = 'page.display.brightness'
        'Set display refresh rate...' = 'page.display.refresh.rate'
        'Show battery health' = 'page.battery.health'
        'Browse Wi-Fi networks...' = 'page.network'
        'Browse Bluetooth devices...' = 'page.bluetooth'
        'Switch input language...' = 'page.input.language'
        'Manage tray icons for the Dock...' = 'page.tray.manage'
        'Connect VPN...' = 'page.vpn.connect'
        'Disconnect VPN...' = 'page.vpn.disconnect'
    }
    $expected = $direct + @($destinations.Keys)
    $noStatus = 'System Center', 'Open Cast', 'Open Project', 'Open notification center', 'Manage tray icons for the Dock...',
        'Show desktop', 'Open Task View', 'Open touch keyboard', 'Share current Wi-Fi...',
        'Toggle camera access',
        'Turn off displays', 'Connect VPN...', 'Disconnect VPN...', 'Open volume mixer', 'Copy public IP address'
    $noStatus += $projectionCommands + $homeMaintenance
    if ('Toggle Bluetooth' -cin $homeCommands.Title) { $expected += 'Toggle Bluetooth' }
    $cameraSetting = $assembly.GetType('JPSoftworks.SystemCenterExtension.SettingsSwitch').GetField('CameraAccess',$static).GetValue($null)
    Assert-Check ($cameraSetting.Uri -ceq 'ms-settings:privacy-webcam' -and
        $cameraSetting.ControlId -ceq 'SystemSettings_CapabilityAccess_Camera_SystemGlobal_ToggleSwitch' -and
        $null -eq $cameraSetting.TurnOnButtonId) 'Camera access targets the Windows device-wide privacy switch'
    $consentType = $assembly.GetType('JPSoftworks.SystemCenterExtension.MediaPrivacyConsent')
    $readConsent = $consentType.GetMethod('ReadSubtitle', $static)
    foreach ($media in 'Camera', 'Microphone') {
        $capability = $consentType.GetField($media, $static).GetValue($null)
        $row = $provider.GetCommandItem("com.jpsoftworks.cmdpal.systemcenter.actions.$($media.ToLowerInvariant()).user.access.toggle")
        $status = $readConsent.Invoke($null, @($capability))
        $ready = [Diagnostics.Stopwatch]::StartNew()
        while ($row.Subtitle -cne $status -and $ready.Elapsed.TotalSeconds -lt 8) { Start-Sleep -Milliseconds 100 }
        Assert-Check ($row.Subtitle -ceq $status) "Home $media access subtitle reports the current user's privacy consent"
    }
    $airplane = $assembly.GetType('JPSoftworks.SystemCenterExtension.AirplaneMode')
    $airplaneItem = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.airplane.toggle')
    $hotspotItem = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.hotspot.toggle')
    $windowsToggles = $assembly.GetType('JPSoftworks.SystemCenterExtension.WindowsToggleCommands')
    $icons = $assembly.GetType('JPSoftworks.SystemCenterExtension.Icons')
    foreach ($toggle in @(
        @('Airplane mode', 'AirplaneMode', $airplaneItem, $airplane.GetMethod('ReadState',$static), 0xEC40),
        @('Mobile hotspot', 'MobileHotspot', $hotspotItem, $windowsToggles.GetMethod('ReadHotspotState',$static), 0xEC44))) {
        $name, $asset, $item, $read, $fallback = $toggle
        $getIcon = $icons.GetMethod($asset,$static)
        foreach ($case in @(@($true, 'Checked'), @($false, 'Unchecked'))) {
            $icon = $getIcon.Invoke($null, @($case[0]))
            Assert-Check ([IO.Path]::GetFileName($icon.Light.Icon) -ceq "$asset-$($case[1])-Light.svg" -and
                [IO.Path]::GetFileName($icon.Dark.Icon) -ceq "$asset-$($case[1])-Dark.svg") "$name uses the $($case[1]) SVGs in both themes"
        }
        $unknown = $getIcon.Invoke($null, @($null))
        Assert-Check ($unknown.Light.Icon -ceq [string][char]$fallback -and
            $unknown.Dark.Icon -ceq [string][char]$fallback) "$name uses a plain glyph when Windows state is unknown"

        $ready = [Diagnostics.Stopwatch]::StartNew()
        do {
            $mode = $read.Invoke($null, @())
            $status = if ($null -eq $mode) { '' } elseif ($mode) { 'On' } else { 'Off' }
            $icon = $getIcon.Invoke($null, @($mode))
            $toggleMatches = $item.Subtitle -ceq $status -and
                $item.Icon.Light.Icon -ceq $icon.Light.Icon -and $item.Icon.Dark.Icon -ceq $icon.Dark.Icon -and
                $item.Command.Icon.Light.Icon -ceq $icon.Light.Icon -and $item.Command.Icon.Dark.Icon -ceq $icon.Dark.Icon
            if ($toggleMatches) { break }
            Start-Sleep -Milliseconds 100
        } while ($ready.Elapsed.TotalSeconds -lt 10)
        Assert-Check $toggleMatches "Home $name subtitle and icons match the current Windows state"
    }

    $nightLight = $assembly.GetType('JPSoftworks.SystemCenterExtension.NightLightWatcher')
    $decodeNightLight = $nightLight.GetMethod('DecodeState', $static)
    $nightLightData = [byte[]]::new(25)
    $nightLightData[23] = 0x10
    Assert-Check ($decodeNightLight.Invoke($null, @(,$nightLightData)) -eq $true) 'Night light recognizes the CloudStore on state'
    $nightLightData[23] = 0xD0
    $nightLightData[24] = 0x0A
    Assert-Check ($decodeNightLight.Invoke($null, @(,$nightLightData)) -eq $false) 'Night light recognizes the CloudStore off state'
    $nightLightData[24] = 0x01
    Assert-Check ($null -eq $decodeNightLight.Invoke($null, @(,$nightLightData)) -and
        $null -eq $decodeNightLight.Invoke($null, @(,[byte[]]::new(24)))) 'Night light leaves malformed or unrecognized CloudStore data unknown'
    $getNightLightIcon = $assembly.GetType('JPSoftworks.SystemCenterExtension.Icons').GetMethod('NightLight', $static)
    foreach ($case in @(@($true, 'Checked'), @($false, 'Unchecked'))) {
        $icon = $getNightLightIcon.Invoke($null, @($case[0]))
        Assert-Check ([IO.Path]::GetFileName($icon.Light.Icon) -ceq "NightLight-$($case[1])-Light.svg" -and
            [IO.Path]::GetFileName($icon.Dark.Icon) -ceq "NightLight-$($case[1])-Dark.svg") "Night light uses the $($case[1]) SVGs in both themes"
    }
    $unknownNightLight = $getNightLightIcon.Invoke($null, @($null))
    Assert-Check ($unknownNightLight.Light.Icon -ceq [string][char]0xE708 -and
        $unknownNightLight.Dark.Icon -ceq [string][char]0xE708) 'Night light shows a moon without a checkbox when the state is unknown'

    $nightLightItem = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.nightlight.toggle')
    $readNightLight = $nightLight.GetMethod('ReadState', $static)
    $ready = [Diagnostics.Stopwatch]::StartNew()
    do {
        $mode = $readNightLight.Invoke($null, @())
        $status = if ($null -eq $mode) { '' } elseif ($mode) { 'On' } else { 'Off' }
        $icon = $getNightLightIcon.Invoke($null, @($mode))
        $nightLightIconsMatch = $nightLightItem.Icon.Light.Icon -ceq $icon.Light.Icon -and
            $nightLightItem.Icon.Dark.Icon -ceq $icon.Dark.Icon -and
            $nightLightItem.Command.Icon.Light.Icon -ceq $icon.Light.Icon -and
            $nightLightItem.Command.Icon.Dark.Icon -ceq $icon.Dark.Icon
        if ($nightLightItem.Subtitle -ceq $status -and $nightLightIconsMatch) { break }
        Start-Sleep -Milliseconds 100
    } while ($ready.Elapsed.TotalSeconds -lt 8)
    Assert-Check ($nightLightItem.Subtitle -ceq $status) 'Home Night light subtitle matches the current Windows state'
    Assert-Check $nightLightIconsMatch 'Home Night light row and command icons match the current Windows state'

    $radioControl = $assembly.GetType('JPSoftworks.SystemCenterExtension.RadioControl')
    $describeWifi = $radioControl.GetMethod('Describe',$static)
    $toggleTarget = $radioControl.GetMethod('ToggleTarget',$static)
    $stateType = $describeWifi.GetParameters()[1].ParameterType.GetElementType()
    foreach ($case in @(
        @('', 'No Wi-Fi radio', ''),
        @('On', 'On', 'Off'),
        @('Off', 'Off', 'On'),
        @('Off,On', 'Mixed', 'Off'),
        @('Disabled', 'Disabled', ''),
        @('Unknown', 'Status unavailable', ''),
        @('Off,Disabled', 'Off (1 of 2 radios adjustable)', 'On'))) {
        $names = @($case[0] -split ',' | Where-Object { $_ })
        $states = [Array]::CreateInstance($stateType, $names.Count)
        for ($i = 0; $i -lt $names.Count; $i++) { $states[$i] = [Enum]::Parse($stateType,$names[$i]) }
        Assert-Check ($describeWifi.Invoke($null,@('Wi-Fi',$states)) -ceq $case[1] -and
            [string]$toggleTarget.Invoke($null,@(,$states)) -ceq $case[2]) "Wi-Fi radio status and toggle direction for $($case[1])"
    }
    $wifiItem = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.wifi.toggle')
    $readRadio = $radioControl.GetMethod('ReadStatusAsync',$static)
    $wifiKind = [Enum]::Parse($readRadio.GetParameters()[0].ParameterType, 'WiFi')
    $readWifi = $readRadio.Invoke($null,@($wifiKind)).GetAwaiter().GetResult().Description
    $ready = [Diagnostics.Stopwatch]::StartNew()
    while ($wifiItem.Subtitle -cne $readWifi -and $ready.Elapsed.TotalSeconds -lt 12) { Start-Sleep -Milliseconds 100 }
    Assert-Check ($wifiItem.Subtitle -ceq $readWifi) 'Home Wi-Fi subtitle matches radio state without requesting access'

    $wifiPageType = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.network').Command.GetType()
    $wifiService = $provider.GetType().GetField('_service',$flags).GetValue($provider)
    $wifiPage = [Activator]::CreateInstance($wifiPageType,$flags,$null,@($wifiService,$airplaneItem,$null),$null)
    $pageStatusType = $wifiPageType.GetNestedType('NetworkPageStatus', [Reflection.BindingFlags]::NonPublic)
    $radioStatusType = $radioControl.GetNestedType('Status', [Reflection.BindingFlags]::NonPublic)
    $buildWifiRows = $wifiPageType.GetMethod('BuildItems', $flags)
    $adapterRows = [Array]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.ActiveNetworkAdapterSnapshot'), 0)
    $networks = [Array]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.WifiNetworkOption'), 0)
    $deniedAccess = [Enum]::Parse($assembly.GetType('JPSoftworks.SystemCenterExtension.WifiAccessState'), 'DeniedByUser')
    $scanStatus = [Activator]::CreateInstance(
        $assembly.GetType('JPSoftworks.SystemCenterExtension.WifiStatusSnapshot'), @($true, $deniedAccess, $false, $networks))

    $allowedAccess = [Enum]::Parse($deniedAccess.GetType(), 'Allowed')
    $failedScan = [Activator]::CreateInstance($scanStatus.GetType(), @($true, $allowedAccess, $false, $networks))
    $failedScan.GetType().GetProperty('ScanFailed').SetValue($failedScan, $true)
    $radioOn = [Activator]::CreateInstance($radioStatusType, @('On', [Enum]::Parse($stateType, 'Off')))
    $failedPage = [Activator]::CreateInstance($pageStatusType, @($adapterRows, $failedScan, $radioOn, $false))
    $failedRows = $buildWifiRows.Invoke($wifiPage, @($failedPage))
    Assert-Check (
        'Rescan Wi-Fi' -in $failedRows.Title -and 'Request or retry Wi-Fi access' -notin $failedRows.Title -and
        ($failedRows | Where-Object Title -ceq 'Available networks').Subtitle -clike '*Try Rescan Wi-Fi*'
    ) 'A failed Wi-Fi scan keeps the rescan action without asking for permission again'

    $radioOff = [Activator]::CreateInstance($radioStatusType, @('Off', [Enum]::Parse($stateType, 'On')))
    $wifiPageType.GetMethod('UpdateWifiRadioStatus',$flags).Invoke($wifiPage,@($radioOff))
    $offStatus = $wifiPageType.GetMethod('ReadStatus',$flags).Invoke($wifiPage,@($true))
    $offRows = $buildWifiRows.Invoke($wifiPage,@($offStatus))
    $offRow = $offRows | Where-Object Title -ceq 'Available networks'
    Assert-Check ($offStatus.Wifi.AccessStatus -eq 'Unknown' -and !$offStatus.Wifi.IsScanning -and
        $offRow.Subtitle.StartsWith('Wi-Fi is off', [StringComparison]::Ordinal) -and
        'Rescan Wi-Fi' -notin $offRows.Title) 'The radio-off placeholder skips scans and takes precedence over unknown Wi-Fi access'

    $wifiAdapterType = $adapterRows.GetType().GetElementType()
    $wiredAdapters = [Array]::CreateInstance($wifiAdapterType, 1)
    $applyWifiStatus = $wifiPageType.GetMethod('ApplyStatus', $flags)
    $offlineRadioRow = $null
    foreach ($case in @(
        @($false, 'Ethernet', 0xF384, 'Wi-Fi off with a local-only Ethernet connection uses the offline Internet indicator'),
        @($true, 'Ethernet', 0xEDA3, 'Wi-Fi off with Ethernet Internet access uses the Ethernet glyph'),
        @($true, 'VPN/PPP', 0xE774, 'Wi-Fi off with Internet access on another adapter uses the globe glyph'))) {
        $wiredAdapters[0] = [Activator]::CreateInstance($wifiAdapterType,
            @('wired-test', 'Test adapter', $false, $true, [long]1000000000, $case[1], $null,
              [string[]]@('192.0.2.1'), [string[]]@(), [string[]]@(), [string[]]@()))
        $radioOffFixture = [Activator]::CreateInstance($pageStatusType, @($wiredAdapters.Clone(), $scanStatus, $radioOff, $case[0]))
        $null = $applyWifiStatus.Invoke($wifiPage, @($radioOffFixture))
        $liveRows = $wifiPageType.GetField('_items', $flags).GetValue($wifiPage)
        $rows = $liveRows.GetType().GetProperty('Items', $flags).GetValue($liveRows)
        $wifiOffRow = $rows | Where-Object Title -ceq 'Available networks'
        $wifiOffSubtitle = if ($case[0]) { 'Wi-Fi is off - Internet access available' } else { 'Wi-Fi is off' }
        Assert-Check ($wifiOffRow.Subtitle -ceq $wifiOffSubtitle -and
            $wifiOffRow.Icon.Dark.Icon -ceq [string][char]$case[2]) $case[3]
        if ($null -eq $offlineRadioRow) { $offlineRadioRow = $wifiOffRow }
        elseif ($case[1] -ceq 'Ethernet') {
            Assert-Check ([object]::ReferenceEquals($offlineRadioRow, $wifiOffRow)) 'Internet access updates the existing Wi-Fi off row'
        }
    }

    $previousSwitch = $null
    $previousCommand = $null
    foreach ($case in @(
        @('Off', 'On', 'Turn Wi-Fi off', 'Wi-Fi page offers Turn Wi-Fi off with Location access denied'),
        @('On', 'Off', 'Turn Wi-Fi on', 'Wi-Fi page offers Turn Wi-Fi on while the radio is off'),
        @($null, 'Disabled', 'Wi-Fi radio', 'Wi-Fi page shows a read-only status when no radio is adjustable'))) {
        $target = $null
        if ($case[0]) { $target = [Enum]::Parse($stateType, $case[0]) }
        $radioStatus = [Activator]::CreateInstance($radioStatusType, @($case[1], $target))
        $pageStatus = [Activator]::CreateInstance($pageStatusType, @($adapterRows, $scanStatus, $radioStatus, $false))
        $rows = $buildWifiRows.Invoke($wifiPage, @($pageStatus))
        $switchRows = @($rows | Where-Object { $_.Section -ceq 'Actions' -and $_.Title -in 'Turn Wi-Fi on', 'Turn Wi-Fi off', 'Wi-Fi radio' })
        Assert-Check ($switchRows.Count -eq 1 -and $switchRows[0].Title -ceq $case[2] -and $switchRows[0].Subtitle -ceq $case[1]) $case[3]

        if ($case[0] -eq 'On') {
            Assert-Check ([object]::ReferenceEquals($previousSwitch,$switchRows[0]) -and
                [object]::ReferenceEquals($previousCommand,$switchRows[0].Command) -and
                $switchRows[0].Command.Name -ceq 'Turn on') 'Turning Wi-Fi off keeps the same toggle row and updates its command'
            Assert-Check ('Wi-Fi is off' -in $rows.Subtitle -and
                'Request or retry Wi-Fi access' -notin $rows.Title) 'Wi-Fi page reports the radio is off before asking for Location access'
        }
        if (!$case[0]) {
            Assert-Check ([object]::ReferenceEquals($previousSwitch,$switchRows[0]) -and
                $switchRows[0].Command.GetType().Name -ceq 'NoOpCommand') 'Wi-Fi availability updates the existing row and clears its action'
        }
        $previousSwitch = $switchRows[0]
        $previousCommand = $previousSwitch.Command
    }

    function Test-AirplaneChange($name, [object[]] $states, [int] $writeResult, $expectedWrite, [string] $expectedMessage) {
        $calls = @{ Reads = 0; Writes = [Collections.Generic.List[int]]::new(); Fallbacks = 0 }
        $get = [Func[Nullable[int]]] {
            $index = [Math]::Min($calls.Reads++, $states.Length - 1)
            return $states[$index]
        }
        $set = [Func[int,int]] { param($value) $calls.Writes.Add($value); return $writeResult }
        $fallback = [Func[string]] { $calls.Fallbacks++; return 'Settings fallback' }
        $message = $airplane.GetMethod('ToggleAndVerify',$static).Invoke($null,@($get,$set,$fallback))
        if ($null -eq $expectedWrite) {
            $ok = $calls.Fallbacks -eq 1 -and $calls.Writes.Count -eq 0
        } else {
            $ok = $calls.Fallbacks -eq 0 -and $calls.Writes.Count -eq 1 -and
                $calls.Writes[0] -eq $expectedWrite -and $calls.Reads -ge 2
        }
        Assert-Check ($ok -and $message -ceq $expectedMessage) $name
    }
    Test-AirplaneChange 'Unavailable COM uses Settings before any write' (,$null) 0 $null 'Settings fallback'
    Test-AirplaneChange 'Unknown radio state uses Settings before any write' @(7) 0 $null 'Settings fallback'
    Test-AirplaneChange 'Turning airplane mode on waits for radio-off confirmation' @(1,1,$null,0) 0 0 'Airplane mode is on.'
    Test-AirplaneChange 'Turning airplane mode off verifies radio-on' @(0,1) 0 1 'Airplane mode is off.'
    Test-AirplaneChange 'A change observed after a COM error succeeds without another toggle' @(1,0) -1 0 'Airplane mode is on.'
    Test-AirplaneChange 'Lost readback after a successful write never retries through Settings' @(0,$null) 0 1 'Windows did not confirm the change to airplane mode.'
    Test-AirplaneChange 'Rejected write reports the unconfirmed change without retrying' @(1,1) -2147024891 0 'Windows could not confirm the change to airplane mode (0x80070005).'
    Assert-Check ($homeCommands.Count -eq $expected.Count -and !(Compare-Object $expected $homeCommands.Title -CaseSensitive)) 'Home offers direct commands and task-specific pickers'
    foreach ($item in $homeCommands) {
        $command = $item.Command
        if ($item.Title -cin $noStatus) {
            Assert-Check ([string]::IsNullOrEmpty($item.Subtitle)) "No descriptive subtitle on Home for $($item.Title)"
        }
        $owner = $commandOwners[$command.Id]
        $resolved = $owner.GetCommandItem($command.Id)
        Assert-Check ($command.Id -and $item.Icon -and $resolved.Title -ceq $item.Title -and
            [object]::ReferenceEquals($resolved.Command,$command)) "Restore Home command $($item.Title)"
        if ($destinations.ContainsKey($item.Title)) {
            Assert-Check ($command.Id -ceq ('com.jpsoftworks.cmdpal.systemcenter.' + $destinations[$item.Title]) -and
                ($command.PSObject.Methods['GetItems'] -or $command.PSObject.Methods['GetContent'])) "Open picker or overview from $($item.Title)"
        } elseif ($item.Title -ceq 'Toggle HDR') {
            Assert-Check ($command.PSObject.Methods['Invoke'] -or $command.PSObject.Methods['GetItems']) 'Home HDR can toggle or select a display'
        } else {
            Assert-Check ($null -ne $command.PSObject.Methods['Invoke']) "Run $($item.Title) directly from Home"
        }
    }

    $refreshPicker = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.display.refresh.rate').Command
    $refreshRows = @($refreshPicker.GetItems())
    Assert-Check ($refreshRows.Count -gt 0 -and @($refreshRows | Where-Object { !$_.Icon }).Count -eq 0) 'Refresh rate picker offers display choices or an unavailable state'
    $batteryPage = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.battery.health').Command
    $capacityRatio = $batteryPage.GetType().GetMethod('CapacityRatio',$static)
    Assert-Check ($capacityRatio.Invoke($null,@(40000,50000)) -eq 0.8 -and $capacityRatio.Invoke($null,@(51000,50000)) -eq 1.02) 'Battery health uses the measured full-charge to design capacity ratio'
    Assert-Check ($null -eq $capacityRatio.Invoke($null,@($null,50000)) -and $null -eq $capacityRatio.Invoke($null,@(40000,0))) 'Battery health leaves missing and invalid capacities unavailable'
    $batteryRows = @($batteryPage.GetItems())
    Assert-Check ((($batteryRows.Title -contains 'Estimated battery health') -and ($batteryRows.Title -contains 'Open battery report')) -or
        ($batteryRows.Count -eq 1 -and $batteryRows[0].Title -ceq 'No battery detected')) 'Battery health distinguishes an absent battery from a capacity estimate'
    $batteryDetails = $batteryPage.GetType().GetMethod('BuildItems',$flags)
    $detailRows = $batteryDetails.Invoke($batteryPage,@($null,79,43500,50000,62500))
    $chargeRow = $detailRows | Where-Object Title -ceq 'Battery charge'
    Assert-Check (
        $chargeRow.Subtitle -ceq '79%' -and $chargeRow.Tags.Count -eq 1 -and
        $chargeRow.Tags[0].Text -cmatch '^(?:\u25FC\uFE0E){8}(?:\u25FB\uFE0E){2}$' -and
        ($detailRows | Where-Object Title -ceq 'Estimated battery health').Subtitle -ceq ('{0:P0} of design capacity' -f 0.8) -and
        ($detailRows | Where-Object Title -ceq 'Remaining capacity').Subtitle -ceq ('{0:0.###} Wh' -f 43.5) -and
        ($detailRows | Where-Object Title -ceq 'Full-charge capacity').Subtitle -ceq '50 Wh' -and
        ($detailRows | Where-Object Title -ceq 'Design capacity').Subtitle -ceq ('{0:0.###} Wh' -f 62.5)
    ) 'Battery details show a charge meter, health, and capacities in Wh'
    $reportRow = $detailRows | Where-Object Title -ceq 'Open battery report'
    Assert-Check ($reportRow.Icon.Dark.Icon -ceq [string][char]0xE8A5 -and
        $reportRow.Command.Icon.Dark.Icon -ceq [string][char]0xE8A5) 'Open battery report uses the document glyph'
    $detailRows = $batteryDetails.Invoke($batteryPage,@($null,0,0,$null,$null))
    $chargeRow = $detailRows | Where-Object Title -ceq 'Battery charge'
    Assert-Check (
        $chargeRow.Subtitle -ceq '0%' -and $chargeRow.Tags.Count -eq 1 -and
        $chargeRow.Tags[0].Text -cmatch '^(?:\u25FB\uFE0E){10}$' -and
        ($detailRows | Where-Object Title -ceq 'Remaining capacity').Subtitle -ceq '0 Wh' -and
        ($detailRows | Where-Object Title -ceq 'Full-charge capacity').Subtitle -ceq 'Unavailable'
    ) 'Battery details show an empty meter at zero charge and distinguish an unreported capacity'
    $chargeRow = $batteryDetails.Invoke($batteryPage,@($null,$null,$null,$null,$null)) | Where-Object Title -ceq 'Battery charge'
    Assert-Check ($chargeRow.Subtitle -ceq 'Unavailable' -and $chargeRow.Tags.Count -eq 0) 'Battery details omit the meter when charge is unavailable'

    $peripheralPage = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.peripheral.batteries').Command
    $peripheralLink = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.power').Command.GetItems() |
        Where-Object Title -ceq 'Peripheral batteries'
    Assert-Check ([object]::ReferenceEquals($peripheralLink.Command,$peripheralPage) -and
        ($peripheralPage.GetItems().Title -join '|') -ceq 'Check Logitech batteries') 'Power opens an on-demand peripheral battery page'

    $receiverType = $assembly.GetType('JPSoftworks.SystemCenterExtension.LogitechReceiver')
    $isReceiver = $receiverType.GetMethod('IsReceiverInterface',$static)
    Assert-Check ($isReceiver.Invoke($null,@('\\?\hid#vid_046d&pid_c52b&mi_02&col01#fixture')) -and
        !$isReceiver.Invoke($null,@('\\?\hid#vid_046d&pid_c548&mi_02&col01#fixture')) -and
        !$isReceiver.Invoke($null,@('\\?\hid#vid_046d&pid_c52b0&mi_02&col01#fixture'))) 'Peripheral battery discovery is scoped to the C52B receiver'

    $logitechType = $assembly.GetType('JPSoftworks.SystemCenterExtension.LogitechBattery')
    $matchesReply = $logitechType.GetMethod('MatchesResponse',$static)
    $featureQuery = [byte[]]@(0x10,1,0,0x0C,0x10,0x04,0)
    $validReply = [byte[]]@(0x10,1,0,0x0C,4,0,0)
    $otherClient = [byte[]]@(0x10,1,0,0x0D,4,0,0)
    $notification = [byte[]]@(0x10,1,0,0,4,0,0)
    $shortError = [byte[]]@(0x10,1,0x8F,0,0x0C,9,0)
    Assert-Check ($matchesReply.Invoke($null,@($featureQuery,$validReply)) -and
        $matchesReply.Invoke($null,@($featureQuery,$shortError)) -and
        !$matchesReply.Invoke($null,@($featureQuery,$otherClient)) -and
        !$matchesReply.Invoke($null,@($featureQuery,$notification)) -and
        !$matchesReply.Invoke($null,@($featureQuery,[byte[]]@(0x10,1,0,0x0C)))) 'HID++ accepts only replies to the active battery request'

    function New-HidReportPipe {
        $name = 'SystemCenter.HidFixture.' + [guid]::NewGuid().ToString('N')
        $mode = [IO.Pipes.PipeOptions]::Asynchronous -bor [IO.Pipes.PipeOptions]::CurrentUserOnly
        $device = [IO.Pipes.NamedPipeServerStream]::new($name,'InOut',1,'Byte',$mode,4096,4096)
        $application = [IO.Pipes.NamedPipeClientStream]::new('.',$name,'InOut',$mode)
        try {
            $connected = $device.WaitForConnectionAsync()
            $application.Connect(2000)
            $null = $connected.WaitAsync([TimeSpan]::FromSeconds(2)).GetAwaiter().GetResult()
            [PSCustomObject]@{ Device=$device; Application=$application }
        } catch {
            $application.Dispose()
            $device.Dispose()
            throw
        }
    }
    $shortPipe = $null
    $longPipe = $null
    try {
        $shortPipe = New-HidReportPipe
        $longPipe = New-HidReportPipe
        $longReply = [byte[]]::new(20)
        ([byte[]]@(0x11,1,0,0x0C,4,0,0)).CopyTo($longReply,0)
        $timeout = [TimeSpan]::FromSeconds(2)
        $null = $shortPipe.Device.WriteAsync($otherClient,0,$otherClient.Length).WaitAsync($timeout).GetAwaiter().GetResult()
        $null = $longPipe.Device.WriteAsync($longReply,0,$longReply.Length).WaitAsync($timeout).GetAwaiter().GetResult()
        $transport = $receiverType.GetMethod('ExchangeAsync',$static)
        $session = @($shortPipe.Application,$longPipe.Application,$featureQuery,[Threading.CancellationToken]::None)
        $reply = $transport.Invoke($null,$session).WaitAsync($timeout).GetAwaiter().GetResult()
        Assert-Check ($reply.Length -eq 20 -and $reply[0] -eq 0x11 -and $reply[4] -eq 4) 'HID++ reads a long reply and cancels the other pending read'
        $reply = $transport.Invoke($null,$session).WaitAsync($timeout).GetAwaiter().GetResult()
        Assert-Check ($null -eq $reply) 'An unanswered HID++ query times out on both report channels'
    } finally {
        if ($longPipe) { $longPipe.Application.Dispose(); $longPipe.Device.Dispose() }
        if ($shortPipe) { $shortPipe.Application.Dispose(); $shortPipe.Device.Dispose() }
    }

    $requests = [Collections.Generic.List[byte[]]]::new()
    $exchange = [Func[byte[],Threading.CancellationToken,Threading.Tasks.Task[byte[]]]] {
        param([byte[]] $request, [Threading.CancellationToken] $cancellation)
        $cancellation.ThrowIfCancellationRequested()
        if ($request.Length -ne 7 -or $request[0] -ne 0x10 -or $request[6] -ne 0) { throw 'Unexpected HID++ report format.' }
        $requests.Add($request)
        [byte[]] $reply = $null
        $slot = $request[1]
        $function = $request[3] -shr 4
        if ($slot -eq 0xFF -and $request[2] -eq 0x83 -and $request[3] -eq 0xB5 -and $request[4] -in (0x40..0x45)) {
            $deviceName = switch ($request[4]) { 0x40 { 'Fixture mouse' } 0x41 { 'Fixture keys' } 0x42 { 'Fixture asleep' } }
            if ($deviceName) {
                $reply = [byte[]]::new(20)
                ([byte[]]@(0x11,0xFF,0x83,0xB5,$request[4],$deviceName.Length)).CopyTo($reply,0)
                [Text.Encoding]::UTF8.GetBytes($deviceName).CopyTo($reply,6)
            }
        } elseif ($slot -in 1,2,3 -and $request[2] -eq 0 -and $function -eq 0 -and
            $request[4] -eq 0x10 -and $request[5] -in 0,4) {
            if ($slot -ne 3) {
                $index = if ($slot -eq 1 -and $request[5] -eq 4) { 4 } elseif ($slot -eq 2 -and $request[5] -eq 0) { 5 } else { 0 }
                $reply = [byte[]]@(0x10,$slot,0,$request[3],$index,0,0)
            }
        } elseif ($slot -eq 1 -and $request[2] -eq 4 -and $function -in 0,1) {
            $reply = if ($function -eq 0) { [byte[]]@(0x10,1,4,$request[3],0x0F,2,0) }
                else { [byte[]]@(0x10,1,4,$request[3],73,4,1) }
        } elseif ($slot -eq 2 -and $request[2] -eq 5 -and $function -in 0,1) {
            $reply = if ($function -eq 1) { [byte[]]@(0x10,2,5,$request[3],4,0,0) }
                else { [byte[]]@(0x10,2,5,$request[3],25,0,0) }
        } else {
            throw 'Unexpected request from the HID++ battery reader.'
        }
        [Threading.Tasks.Task]::FromResult[byte[]]($reply)
    }
    $batteryReader = [Activator]::CreateInstance($logitechType,@($exchange))
    $readLogitech = $logitechType.GetMethod('ReadAsync',$flags)
    $logitechReadings = [Activator]::CreateInstance($readLogitech.GetParameters()[0].ParameterType)
    $null = $readLogitech.Invoke($batteryReader,@($logitechReadings,[Threading.CancellationToken]::None)).GetAwaiter().GetResult()
    Assert-Check ($logitechReadings.Count -eq 2 -and $logitechReadings[0].Name -ceq 'Fixture mouse' -and
        $logitechReadings[0].Percent -eq 73 -and $logitechReadings[0].ChargeStatus -ceq 'Charging' -and
        $logitechReadings[1].Name -ceq 'Fixture keys' -and $null -eq $logitechReadings[1].Percent -and
        $logitechReadings[1].Level -ceq 'Low') 'Logitech battery reads preserve precise and coarse levels'
    Assert-Check (@($requests | Where-Object { $_[1] -eq 3 }).Count -eq 1 -and
        @($requests | Where-Object { $_[1] -eq 0xFF }).Count -eq 6) 'HID++ skips empty slots and does not retry an unresponsive device'

    $peripheralType = $peripheralPage.GetType()
    $scanType = $assembly.GetType('JPSoftworks.SystemCenterExtension.PeripheralBatteryScan')
    $scan = [Activator]::CreateInstance($scanType,@($logitechReadings,$null))
    $completionType = [Threading.Tasks.TaskCompletionSource[object]].GetGenericTypeDefinition().MakeGenericType($scanType)
    $completion = [Activator]::CreateInstance($completionType)
    $readerType = $peripheralType.GetConstructors($flags).Where({ $_.GetParameters().Length -eq 2 })[0].GetParameters()[1].ParameterType
    $token = [Linq.Expressions.Expression]::Parameter([Threading.CancellationToken], 'token')
    $returnValue = [Linq.Expressions.Expression]::Constant($completion.Task,$readerType.GetGenericArguments()[1])
    $scanReader = [Linq.Expressions.Expression]::Lambda($readerType,$returnValue,[Linq.Expressions.ParameterExpression[]]@($token)).Compile()
    $fixturePeripheralPage = [Activator]::CreateInstance($peripheralType,$flags,$null,@($wifiService,$scanReader),$null)
    try {
        $check = $fixturePeripheralPage.GetItems()[0].Command
        $null = $check.Invoke()
        Assert-Check ('Checking batteries...' -cin $fixturePeripheralPage.GetItems().Title) 'Peripheral batteries show a pending check while HID results are outstanding'
        $completion.SetResult($scan)
        $ready = [Diagnostics.Stopwatch]::StartNew()
        do {
            $peripheralRows = $fixturePeripheralPage.GetItems()
            if ('Fixture mouse' -cin $peripheralRows.Title) { break }
            Start-Sleep -Milliseconds 25
        } while ($ready.Elapsed.TotalSeconds -lt 4)
        $precise = $peripheralRows | Where-Object Title -ceq 'Fixture mouse'
        $coarse = $peripheralRows | Where-Object Title -ceq 'Fixture keys'
        Assert-Check ($precise.Subtitle -ceq '73% - Charging' -and $precise.Tags.Count -eq 1 -and
            $precise.Tags[0].Text -cmatch '^(?:\u25FC\uFE0E){7}(?:\u25FB\uFE0E){3}$' -and
            $coarse.Subtitle -ceq 'Low' -and $coarse.Tags.Count -eq 0) 'Peripheral battery rows show meters only for reported percentages'
    } finally { $fixturePeripheralPage.Dispose() }

    $overview = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.home').Command
    $sections = @($overview.GetItems() | Where-Object { $_.Command.Id -like 'com.jpsoftworks.cmdpal.systemcenter.page.*' })
    Assert-Check ($sections.Count -eq 11 -and $overview.Id -ceq 'com.jpsoftworks.cmdpal.systemcenter.page.home') 'Home opens the main System Center destinations'
    foreach ($section in $sections) {
        $page = $provider.GetCommandItem($section.Command.Id).Command
        Assert-Check ([object]::ReferenceEquals($page,$section.Command)) "Restore original page ID for $($section.Title)"
        $rows = $page.GetItems()
        Assert-Check ($rows.Count -gt 0) "Read $($section.Title)"
        if ($page.Id -ceq 'com.jpsoftworks.cmdpal.systemcenter.page.projection') {
            $panelRows = @($rows | Where-Object { $_.Title -cin 'Open Cast', 'Open Project' })
            Assert-Check (($panelRows.Title -join '|') -ceq 'Open Cast|Open Project' -and
                !($panelRows | Where-Object Subtitle)) 'Cast and Project use titles alone on the Projection page'
            foreach ($mode in 'internal', 'extend', 'duplicate', 'external') {
                $id = "com.jpsoftworks.cmdpal.systemcenter.actions.project.$mode"
                $row = $rows | Where-Object { $_.Command.Id -ceq $id }
                Assert-Check ([string]::IsNullOrEmpty($row.Subtitle) -and
                    $provider.GetCommandItem($id).Title -ceq "Set projection mode - $($row.Title)") "Display Switch uses only the $mode mode title and Home restores its ID"
            }
        }
        foreach ($row in $rows) {
            $id = $row.Command.Id
            if ($id) {
                Assert-Check ($null -ne $provider.GetCommandItem($id)) "Restore $id"
            }
        }
    }

    $reportPage = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.report.problem').Command
    $reportContext = $systemCommands[0].MoreCommands | Where-Object Title -ceq 'Report a problem'
    Assert-Check ([object]::ReferenceEquals($reportContext.Command,$reportPage) -and $reportPage.ShowDetails) 'System Center also opens the report page from its context menu'
    $reportRows = $reportPage.GetItems()
    Assert-Check ($reportRows.Count -eq 4 -and $reportRows[0].Title -ceq 'Save diagnostic logs to Desktop' -and
        $reportRows[1].Title -ceq 'Open GitHub Issues' -and $reportRows[2].GetType().Name -ceq 'Separator' -and
        $reportRows[3].Title -ceq 'Detailed logging' -and $reportRows[0].Details.Body -like '*review the ZIP*' -and
        [object]::ReferenceEquals($reportRows[0].Details,$reportRows[3].Details)) 'Report a problem provides export, issue reporting, and diagnostic instructions'

    $logType = $assembly.GetType('JPSoftworks.SystemCenterExtension.DiagnosticLog', $true)
    $logPathProperty = $logType.GetProperty('DirectoryPath',$flags)
    $defaultLog = $logType.GetProperty('Current',$static).GetValue($null)
    $expectedLogPath = Join-Path $env:LOCALAPPDATA 'JPSoftworks/SystemCenterExtension/Logs'
    Assert-Check ($logPathProperty.GetValue($defaultLog) -eq [IO.Path]::GetFullPath($expectedLogPath)) 'Logs use the requested local AppData directory'
    $fixtureRoot = [IO.Directory]::CreateTempSubdirectory('SystemCenter-Report-')
    $fixtureLog = $null
    try {
        $logDir = $fixtureRoot.CreateSubdirectory('Logs').FullName
        $zipDir = $fixtureRoot.CreateSubdirectory('Desktop').FullName
        $fixtureLog = [Activator]::CreateInstance($logType,$flags,$null,@($logDir),$null)
        $opened = [Collections.Generic.List[string]]::new()
        $launch = [Func[string,bool]]{ param($uri) $opened.Add($uri); return $opened.Count -eq 1 }.GetNewClosure()
        $report = [Activator]::CreateInstance($reportPage.GetType(),$flags,$null,@($fixtureLog,$launch,$zipDir),$null)
        $rows = $report.GetItems()
        $toggle = $rows[3]
        Assert-Check ($toggle.Tags[0].Text -ceq 'Disabled' -and $toggle.Command.Name -ceq 'Enable') 'Detailed logging starts disabled in a new logging session'
        $writeFailure = $logType.GetMethod('WriteFailure',$flags)
        $errorFixture = [ComponentModel.Win32Exception]::new(5, 'private fixture value')
        $debugLevel = [Serilog.Events.LogEventLevel]::Debug
        $null = $writeFailure.Invoke($fixtureLog,@('Before enabling',$errorFixture,$debugLevel))
        $null = $writeFailure.Invoke($fixtureLog,@('Fixture warning',$errorFixture,[Serilog.Events.LogEventLevel]::Warning))
        $toggleResult = $toggle.Command.Invoke()
        Assert-Check ($toggleResult.Kind -eq 'KeepOpen' -and $toggle.Tags[0].Text -ceq 'Enabled' -and
            $toggle.Command.Name -ceq 'Disable') 'The detailed logging action updates its state in place'
        $null = $writeFailure.Invoke($fixtureLog,@('While enabled',$errorFixture,$debugLevel))
        $null = $toggle.Command.Invoke()
        $null = $writeFailure.Invoke($fixtureLog,@('After disabling',$errorFixture,$debugLevel))
        $issueResult = $rows[1].Command.Invoke()
        Assert-Check ($issueResult.Kind -eq 'KeepOpen' -and $opened.Count -eq 1 -and
            $opened[0] -ceq 'https://github.com/jiripolasek/SystemCenterExtension/issues') 'Open GitHub Issues uses the System Center tracker'
        $declined = $rows[1].Command.Invoke()
        Assert-Check ($declined.Args.Result.Kind -eq 'KeepOpen' -and $declined.Args.Message -like '*could not open GitHub Issues*') 'A rejected issue-tracker launch gives feedback on the report page'

        [IO.File]::WriteAllText((Join-Path $logDir 'log-20000101.txt'),'Previous session')
        [IO.File]::WriteAllText((Join-Path $logDir 'settings.json'),'unrelated')
        $saveArchive = $logType.GetMethod('SaveArchive',$flags)
        $saveResult = $rows[0].Command.Invoke()
        $ready = [Threading.SpinWait]::SpinUntil([Func[bool]]{ [IO.Directory]::GetFiles($zipDir,'*.zip').Length -gt 0 }, 10000)
        Assert-Check ($saveResult.Kind -eq 'KeepOpen' -and $ready) 'Save diagnostic logs publishes a completed ZIP in the Desktop folder'
        $zipPath = [IO.Directory]::GetFiles($zipDir,'*.zip')[0]
        $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            Assert-Check ([IO.Path]::GetDirectoryName($zipPath) -eq $zipDir -and $zip.Entries.Count -eq 2 -and
                $null -ne $zip.GetEntry('log-20000101.txt') -and !$zip.GetEntry('settings.json')) 'Diagnostic ZIP contains just the active and rolled log files'
            $active = $zip.Entries | Where-Object Name -cne 'log-20000101.txt'
            $reader = [IO.StreamReader]::new($active.Open())
            try { $logText = $reader.ReadToEnd() } finally { $reader.Dispose() }
            Assert-Check ($logText.Contains('Fixture warning: Win32Exception (Win32 5)') -and $logText.Contains('While enabled') -and
                !$logText.Contains('Before enabling') -and !$logText.Contains('After disabling') -and
                !$logText.Contains('private fixture value')) 'Export captures standard failures and only the enabled debug interval without exception messages'
        } finally { $zip.Dispose() }

        $secondZip = $saveArchive.Invoke($fixtureLog,@($zipDir))
        Assert-Check ($zipPath -ne $secondZip -and [IO.File]::Exists($zipPath)) 'Repeated diagnostic exports preserve previous archives'
        $lockedLog = [IO.File]::Open((Join-Path $logDir 'log-20000101.txt'), 'Open', 'ReadWrite', 'None')
        try {
            $failed = $false
            try { $null = $saveArchive.Invoke($fixtureLog,@($zipDir)) } catch { $failed = $_.Exception.GetBaseException() -is [IO.IOException] }
            Assert-Check ($failed -and [IO.Directory]::GetFiles($zipDir).Length -eq 2) 'An unreadable log leaves no incomplete diagnostic ZIP'
        } finally { $lockedLog.Dispose() }
    } finally {
        if ($fixtureLog) { $fixtureLog.Dispose() }
        if ($fixtureRoot.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())) {
            $fixtureRoot.Delete($true)
        }
    }

    $bands = @($registrations.Values | ForEach-Object { $_.GetDockBands() } | Sort-Object Title)
    $bandOwners = @{}
    foreach ($owner in $registrations.Values) {
        foreach ($band in $owner.GetDockBands()) {
            $bandOwners.Add($band.Command.Id, $owner)
        }
    }
    $expectedBandCounts = 1, 0, 1, 2, 2, 4, 3, 1, 3
    $bandCounts = @($registrations.Values | ForEach-Object { $_.GetDockBands().Count })
    Assert-Check ($bands.Count -eq 17 -and ($bandCounts -join ',') -ceq ($expectedBandCounts -join ',')) 'All Dock bands belong to their provider'
    $bandNames = 'Accessibility', 'Battery & power', 'Bluetooth devices', 'Cast & projection', 'Input language', 'Local IP',
        'Microphone mute', 'Notification center', 'Public IP', 'Quick controls', 'Show desktop', 'System menu', 'Task View', 'Touch keyboard',
        'Tray icons', 'Volume & mixer', 'Wi-Fi & network'
    $pickerTitles = $bandNames | ForEach-Object { "System Center - $_" }
    Assert-Check (($bands.Title -join '|') -ceq ($pickerTitles -join '|')) 'Add band lists System Center titles in alphabetical order'
    foreach ($band in $bands) {
        $contents = $band.Command.GetItems()
        $restoredBand = $bandOwners[$band.Command.Id].GetCommandItem($band.Command.Id)
        if ($band.Command.Id -ceq 'com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.notification-area') {
            Assert-Check ($restoredBand.Command.Id -ceq $band.Command.Id) 'Restore notification-area band'
            continue
        }
        Assert-Check ($contents.Count -eq 1 -and $band.Command.Id.StartsWith('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.') -and
            $restoredBand.Command.Id -ceq $band.Command.Id) "Restore single-item $($band.Title) dock shortcut"
    }
    $quickBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.quick.controls')
    $quickPage = $quickBand.Command.GetItems()[0].Command
    $quickRows = $quickPage.GetItems()
    $otherBands = @($bands | Where-Object { $_.Command.Id -cne $quickBand.Command.Id })
    Assert-Check ($quickPage.PlaceholderText -ceq 'Search quick controls' -and
        [object]::ReferenceEquals($quickPage,$provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.quick.controls').Command)) 'Restore the searchable Quick controls page'
    $quickBandNames = @($otherBands.Title -replace '^System Center - ', '') + 'Volume'
    Assert-Check (!(Compare-Object $quickRows.Title $quickBandNames -CaseSensitive)) 'Quick controls includes all enabled bands and Volume'
    $titleOnlyControls = 'Bluetooth devices', 'Cast & projection', 'Input language', 'Microphone mute', 'Task View', 'Touch keyboard', 'Volume'
    $titleOnlyRows = @($quickRows | Where-Object { [string]::IsNullOrWhiteSpace($_.Subtitle) })
    Assert-Check (($titleOnlyRows.Title -join '|') -ceq ($titleOnlyControls -join '|')) 'Quick controls omits subtitles for self-explanatory titles'
    $staticQuickControls = 'Cast & projection', 'Show desktop', 'System menu', 'Task View', 'Touch keyboard'
    Assert-Check (@($quickRows | Where-Object { $_.Title -cin $staticQuickControls -and $_.Tags.Count }).Count -eq 0) 'Quick controls omits tags for actions without live status'
    foreach ($band in $otherBands) {
        $row = $quickRows | Where-Object { "System Center - $($_.Title)" -ceq $band.Title }
        Assert-Check ($row.GetProperties()[$dockPinTarget] -ceq $band.Command.Id) "Quick controls pins the live $($row.Title) band"
        if ($row.Title -ceq 'Tray icons') {
            Assert-Check ([object]::ReferenceEquals($row.Command,$band.Command)) 'Quick controls opens the Tray icons page'
            continue
        }
        $source = $band.Command.GetItems()[0]
        Assert-Check ([object]::ReferenceEquals($row.Command,$source.Command) -and
            ($row.MoreCommands.Title -join '|') -ceq ($source.MoreCommands.Title -join '|')) "Quick controls shares the command and context actions for $($row.Title)"
    }
    $visibilitySettings = [IO.Path]::GetTempFileName()
    $otherProfile = [IO.Path]::GetTempFileName()
    $visibilityProvider = $null
    try {
        $settingsProfile = [PSCustomObject]@{ Path = $visibilitySettings }
        $getPath = { $settingsProfile.Path }.GetNewClosure()
        $prefix = 'fixture!App!'
        $visibilityType = $assembly.GetType('JPSoftworks.SystemCenterExtension.CmdPalProviderVisibility', $true)
        $visibility = $visibilityType.GetConstructors($flags)[0].Invoke(@($prefix,[Func[string]]$getPath))
        $visibilityProvider = $provider.GetType().GetConstructor($flags,$null,[type[]]@($visibilityType),$null).Invoke(@($visibility))
        $fixtureHome = $visibilityProvider.TopLevelCommands()[0].Command
        $fixtureQuick = $visibilityProvider.TopLevelCommands()[1].Command

        $settings = @{ ProviderSettings = @{} }
        foreach ($group in 'Volume', 'Accessibility', 'TrayNotifications', 'Connectivity', 'Display', 'Power') {
            $settings.ProviderSettings["$prefix$group"] = @{ IsEnabled = $false }
        }
        $settings.ProviderSettings['some-other-extension!App!Audio'] = @{ IsEnabled = $false }
        [IO.File]::WriteAllText($visibilitySettings, ($settings | ConvertTo-Json -Depth 4 -Compress))
        [IO.File]::WriteAllText($otherProfile, '{"ProviderSettings":{}}')
        $visibleHome = @($fixtureHome.GetItems() | Where-Object Command)
        $visibleQuick = $fixtureQuick.GetItems()
        Assert-Check (($visibleHome.Title -join '|') -ceq 'System|Volume & mixer|Input language|Refresh|Report a problem') 'Home hides disabled destinations and display actions'
        Assert-Check (($visibleQuick.Title -join '|') -ceq 'Input language|Microphone mute|System menu|Touch keyboard|Volume & mixer') 'Quick controls hides disabled groups'
        Assert-Check ('Desktop' -cnotin ($visibleQuick | Where-Object Title -ceq 'System menu').MoreCommands.Title) 'Quick controls hides disabled Display shortcuts from System menu'
        Assert-Check (!$visibilityProvider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.network') -and
            !$visibilityProvider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.projection') -and
            !$visibilityProvider.GetCommandItem($previousCommandPrefix + 'dock.shortcut.projection') -and
            $visibilityProvider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.audio')) 'Home resolves only enabled groups'
        $settingsProfile.Path = $otherProfile
        Assert-Check ($fixtureQuick.GetItems().Count -eq $quickRows.Count) 'Another CmdPal profile keeps separate visibility'
        $settingsProfile.Path = $visibilitySettings
        [IO.File]::WriteAllText($visibilitySettings, '{"ProviderSettings":')
        Assert-Check ($fixtureQuick.GetItems().Count -eq $visibleQuick.Count) 'A partial settings write preserves the last enabled groups'
        [IO.File]::WriteAllText($visibilitySettings, '{"ProviderSettings":{}}')
        Assert-Check ($fixtureHome.GetItems().Count -eq $overview.GetItems().Count -and
            $fixtureQuick.GetItems().Count -eq $quickRows.Count) 'Open pages show re-enabled providers'
    } finally {
        if ($visibilityProvider) { $visibilityProvider.Dispose() }
        Remove-Item -LiteralPath $visibilitySettings,$otherProfile
    }

    $bandAliases = @{
        'Toggle microphone mute' = 'microphone'
        'Open notification center' = 'notifications'
        'Browse Wi-Fi networks...' = 'network'
        'Wi-Fi & network' = 'network'
        'Browse Bluetooth devices...' = 'bluetooth'
        'Bluetooth devices' = 'bluetooth'
        'Switch input language...' = 'input.language'
        'Input language' = 'input.language'
        'Show desktop' = 'desktop.show'
        'Open Task View' = 'taskview'
        'Open touch keyboard' = 'touch.keyboard'
        'Volume & mixer' = 'audio'
        'Battery & power' = 'power'
        'Accessibility' = 'accessibility'
        'Cast & projection' = 'projection'
        'System' = 'system'
    }
    foreach ($row in @($homeCommands) + @($overview.GetItems())) {
        if ($bandAliases.ContainsKey($row.Title)) {
            Assert-Check ($row.GetProperties()[$dockPinTarget] -ceq "com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.$($bandAliases[$row.Title])") "Pin $($row.Title) to its existing band"
        }
    }
    foreach ($row in @($homeCommands | Where-Object { $_.Command -is [Microsoft.CommandPalette.Extensions.IPage] -or $_.Title -eq 'Toggle HDR' })) {
        $targetId = $row.GetProperties()[$dockPinTarget]
        $owner = $commandOwners[$row.Command.Id]
        $pin = $owner.GetCommandItem($targetId)
        $buttons = $pin.Command.GetItems()
        Assert-Check ($pin.Command.Id -ceq $targetId -and @($buttons).Count -eq 1 -and $buttons[0].Command.Id -ceq $row.Command.Id) "Pin $($row.Title) as one dock button"
    }
    foreach ($page in 'system.drives', 'system.users', 'usb.eject', 'power.mode', 'tray.overflow') {
        $owner = if ($page -ceq 'tray.overflow') { $trayProvider } else { $provider }
        $pin = $owner.GetCommandItem("com.jpsoftworks.cmdpal.systemcenter.dock.pin.page.$page")
        Assert-Check ($pin.Command.Id -notin $bands.Command.Id -and $pin.Command.GetItems()[0].Command.Id -ceq "com.jpsoftworks.cmdpal.systemcenter.page.$page") "Restore single-button $page only from an explicit pin"
    }
    Assert-Check (!$provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.pin.page.public.ip.setup')) 'An internal consent step cannot be restored as a shortcut'
    $staticPins = 'audio.settings', 'accessibility.sticky.keys', 'accessibility.mono.audio', 'accessibility.settings',
        'network.speed.test', 'wifi.settings', 'wifi.known.networks', 'vpn.settings', 'bluetooth.settings', 'language.settings',
        'display.settings', 'projection.settings', 'power.settings', 'battery.report'
    foreach ($suffix in $staticPins) {
        $id = "com.jpsoftworks.cmdpal.systemcenter.actions.$suffix"
        $owner = if ($suffix.StartsWith('accessibility.')) { $accessibilityProvider } else { $provider }
        $restoredPin = $owner.GetCommandItem($id)
        Assert-Check ($restoredPin.Command.Id -ceq $id -and $restoredPin.Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand]) "Restore $suffix as a direct dock action"
    }
    foreach ($role in 'output', 'input') {
        $devicePicker = $provider.GetCommandItem("com.jpsoftworks.cmdpal.systemcenter.page.audio.$role").Command
        foreach ($endpoint in ($devicePicker.GetItems() | Where-Object { $_.Command.Id -like 'com.jpsoftworks.cmdpal.systemcenter.actions.audio.*' })) {
            $restoredEndpoint = $provider.GetCommandItem($endpoint.Command.Id)
            Assert-Check ($restoredEndpoint.Command.Id -ceq $endpoint.Command.Id -and $restoredEndpoint.Title -ceq $endpoint.Title) "Restore the selected $role endpoint by identity"
        }
    }
    $absentId = 'com.jpsoftworks.cmdpal.systemcenter.actions.audio.output.' + [guid]::NewGuid().ToString('D')
    Assert-Check ($provider.GetCommandItem($absentId).Subtitle -like '*saved audio device currently unavailable*') 'An unavailable saved audio endpoint retains its dock identity'
    $numericBands = 'audio', 'bluetooth', 'local.ip', 'notifications', 'power', 'public.ip'
    foreach ($suffix in $numericBands + @('input.language', 'microphone', 'network')) {
        $id = "com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.$suffix"
        $dockItem = $bandOwners[$id].GetCommandItem($id).Command.GetItems()[0]
        $attributes = $dockItem.GetProperties()
        $prefix = 'Microsoft.CommandPalette.Dock.'
        Assert-Check ($attributes[$prefix + 'MinLabelWidth'] -clike 'text:?*' -and
            $attributes[$prefix + 'SubtitleWidth'] -clike 'text:?*' -and
            ($suffix -notin $numericBands -or $attributes[$prefix + 'TabularDigits'] -eq $true)) "Dock label hints on the rendered $suffix item"
    }
    $networkDock = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.network').Command.GetItems()[0]
    $networkActions = @($networkDock.MoreCommands | Where-Object { $_.Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] })
    $expectedNetworkActions = 'Network & internet settings', 'Diagnose network problems', 'Copy local IP address',
        'Copy public IP address', 'Internet speed test', 'Toggle Wi-Fi', 'Toggle airplane mode'
    Assert-Check (($networkActions.Title -join '|') -ceq ($expectedNetworkActions -join '|')) 'Network dock groups radio toggles after connection shortcuts'
    $networkMenuRows = [ordered]@{
        'Network dock' = $networkDock
        'Home Wi-Fi browser' = ($homeCommands | Where-Object Title -ceq 'Browse Wi-Fi networks...')
        'System Center network row' = ($sections | Where-Object Title -ceq 'Wi-Fi & network')
    }
    foreach ($entry in $networkMenuRows.GetEnumerator()) {
        $wifiAction = $entry.Value.MoreCommands | Where-Object Title -ceq 'Toggle Wi-Fi'
        $airplaneAction = $entry.Value.MoreCommands | Where-Object Title -ceq 'Toggle airplane mode'
        Assert-Check ([object]::ReferenceEquals($wifiAction.Command,$wifiItem.Command) -and
            [object]::ReferenceEquals($airplaneAction.Command,$airplaneItem.Command)) "$($entry.Key) uses the Home radio commands"
    }

    $bluetoothMenu = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.bluetooth').Command.GetItems()[0].MoreCommands
    $networkAirplane = $networkDock.MoreCommands | Where-Object Title -ceq 'Toggle airplane mode'
    $bluetoothAirplane = $bluetoothMenu | Where-Object Title -ceq 'Toggle airplane mode'
    Assert-Check ([object]::ReferenceEquals($networkAirplane.Command, $airplaneItem.Command) -and
        [object]::ReferenceEquals($bluetoothAirplane.Command, $airplaneItem.Command) -and
        $null -eq $networkAirplane.Icon -and $null -eq $bluetoothAirplane.Icon) 'Network and Bluetooth menus inherit the current Airplane mode command icon'
    Assert-Check (($bluetoothMenu.Title -join '|') -ceq 'Open Bluetooth settings||Toggle Bluetooth|Toggle airplane mode' -and
        $bluetoothMenu[1] -is [Microsoft.CommandPalette.Extensions.ISeparatorContextItem]) 'Bluetooth dock groups the radio toggles after settings'
    Assert-Check ($bluetoothMenu[0].Command.Id -ceq 'com.jpsoftworks.cmdpal.systemcenter.actions.bluetooth.settings' -and
        $bluetoothMenu[0].Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand]) 'Bluetooth dock opens Windows Bluetooth settings'
    $bluetoothToggle = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.bluetooth.toggle')
    Assert-Check ([object]::ReferenceEquals($bluetoothMenu[2].Command,$bluetoothToggle.Command) -and
        [object]::ReferenceEquals($bluetoothMenu[3].Command,$airplaneItem.Command)) 'Bluetooth dock uses the Home radio commands'

    $dockMenus = [ordered]@{
        'projection' = 'Display settings|Projecting to this PC settings||Open Cast|Open Project||Toggle HDR|Toggle presentation mode'
        'input.language' = 'Open language settings||Next input language'
        'touch.keyboard' = 'Typing settings||Switch input language...|Next input language'
        'desktop.show' = 'Taskbar settings||Toggle desktop icons'
        'taskview' = 'Multitasking settings||Show desktop'
        'quick.controls' = 'Open System Center'
    }
    foreach ($entry in $dockMenus.GetEnumerator()) {
        $menu = $provider.GetCommandItem("com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.$($entry.Key)").Command.GetItems()[0].MoreCommands
        $titles = foreach ($action in $menu) {
            if ($action -is [Microsoft.CommandPalette.Extensions.ISeparatorContextItem]) { '' }
            elseif ($action.Command) { $action.Title }
        }
        Assert-Check (($titles -join '|') -ceq $entry.Value) "Dock menu order and commands for $($entry.Key)"
    }
    $languageMenu = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.input.language').Command.GetItems()[0].MoreCommands
    $keyboardMenu = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.touch.keyboard').Command.GetItems()[0].MoreCommands
    $nextLanguage = $homeCommands | Where-Object Title -ceq 'Next input language'
    Assert-Check ([object]::ReferenceEquals($languageMenu[-1].Command,$nextLanguage.Command) -and
        [object]::ReferenceEquals($keyboardMenu[-1].Command,$nextLanguage.Command)) 'Both keyboard dock menus use the Home layout command'

    $powerDock = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.power').Command.GetItems()[0]
    $modernPower = [OperatingSystem]::IsWindowsVersionAtLeast(10, 0, 22000)
    $powerSettingsTitle = $modernPower ? 'Power & battery settings' : 'Power & sleep settings'
    Assert-Check ($powerDock.MoreCommands[0].Title -ceq $powerSettingsTitle -and
        $powerDock.MoreCommands[0].Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand]) 'Power dock opens Windows power settings'

    $notificationDock = $trayProvider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.notifications').Command.GetItems()[0]
    Assert-Check ($notificationDock.MoreCommands.Count -eq 1 -and $notificationDock.MoreCommands[0].Title -ceq 'Notification settings' -and
        $notificationDock.MoreCommands[0].Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand]) 'Notification dock opens Windows notification settings'

    $notificationProbe = [JPSoftworks.SystemCenterExtension.SystemCenterExtensionCommandsProvider]::new()
    try {
        $probeType = $notificationProbe.GetType()
        $notificationFeature = $probeType.GetField('_notifications',$flags).GetValue($notificationProbe)
        $notificationType = $notificationFeature.GetType()
        $audioFeature = $probeType.GetField('_audio',$flags).GetValue($notificationProbe)
        $audioFeatureType = $audioFeature.GetType()
        $apply = $notificationType.GetMethod('UpdateNotificationVisuals',$flags)
        $item = $notificationType.GetField('_dockNotificationItem',$flags).GetValue($notificationFeature)
        $homeNotification = $notificationType.GetField('_openNotificationCenterItem',$flags).GetValue($notificationFeature)
        $probeQuickPage = $probeType.GetField('_quickControlsPage',$flags).GetValue($notificationProbe)
        $notificationBand = $notificationType.GetProperty('NotificationsBand',$flags).GetValue($notificationFeature)
        $command = $item.Command
        foreach ($case in @(
            @([uint32]0,'-','No notifications'),
            @([uint32]1,'1','1 notification'),
            @([uint32]3,'3','3 notifications'),
            @([uint32]0,'-','No notifications'),
            @($null,'Open notifications',''))) {
            $null = $apply.Invoke($notificationFeature,@($case[0]))
            Assert-Check ($item.Title -ceq $case[1] -and $item.Subtitle -ceq $case[2] -and
                [object]::ReferenceEquals($item.Command,$command) -and $homeNotification.Title -ceq 'Open notification center') "Notification dock title '$($case[1])'"
            Assert-Check ($notificationBand.Subtitle -ceq $item.Subtitle -and
                [object]::ReferenceEquals($notificationBand.Icon,$item.Icon)) "Notification band updates in place for '$($case[1])'"
        }
        $dockVolume = $audioFeatureType.GetField('_dockAudioPageItem',$flags).GetValue($audioFeature)
        $quickVolume = $probeQuickPage.GetItems() | Where-Object Title -ceq 'Volume & mixer'
        $applyAudio = $audioFeatureType.GetMethod('UpdateAudioVisuals',$flags)
        $null = $applyAudio.Invoke($audioFeature,@($false))
        $expectedVolumeTag = if ($dockVolume.Title -ceq 'Volume') { 'Unavailable' } else { $dockVolume.Title }
        Assert-Check ($quickVolume.Title -ceq 'Volume & mixer' -and $quickVolume.Subtitle -ceq 'Adjust volume, mix app audio, and switch devices' -and
            $quickVolume.Tags.Count -eq 1 -and $quickVolume.Tags[0].Text -ceq $expectedVolumeTag -and
            $quickVolume.Tags[0].ToolTip) 'Quick controls puts playback status in its tag and keeps the action description'
        $dockVolume.MoreCommands = $item.MoreCommands
        Assert-Check ([object]::ReferenceEquals($quickVolume.MoreCommands[0],$item.MoreCommands[0])) 'Quick controls updates the context actions in place'
    } finally { $notificationProbe.Dispose() }
    $showDesktop = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.desktop.show')
    $showDesktopBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.desktop.show')
    $showDesktopDockItem = $showDesktopBand.Command.GetItems()[0]
    Assert-Check ($showDesktopDockItem.Title -ceq 'Show desktop' -and $showDesktopDockItem.Icon -and
        $showDesktop.Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] -and
        [object]::ReferenceEquals($showDesktop.Command,$showDesktopDockItem.Command)) 'Home and the dock share the Show desktop action'

    $taskView = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.taskview.open')
    $taskViewBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.taskview')
    $taskViewDockItem = $taskViewBand.Command.GetItems()[0]
    Assert-Check ($taskViewDockItem.Title -ceq 'Open Task View' -and $taskViewDockItem.Icon -and
        $taskView.Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] -and
        [object]::ReferenceEquals($taskView.Command,$taskViewDockItem.Command)) 'Home and the dock share the Task View action'
    Assert-Check ($showDesktopDockItem.Subtitle -ceq 'Select again to restore windows' -and
        [string]::IsNullOrEmpty($taskViewDockItem.Subtitle) -and
        ($quickRows | Where-Object Title -ceq 'Show desktop').Subtitle -ceq $showDesktopDockItem.Subtitle -and
        ($quickRows | Where-Object Title -ceq 'Task View').Subtitle -ceq $taskViewDockItem.Subtitle) 'Desktop commands share the same concise subtitles with Quick controls'

    $touchKeyboard = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.touch.keyboard.open')
    $touchKeyboardBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.touch.keyboard')
    Assert-Check ([object]::ReferenceEquals($touchKeyboard.Command,$touchKeyboardBand.Command.GetItems()[0].Command)) 'Home and the dock share the touch keyboard action'

    $systemId = 'com.jpsoftworks.cmdpal.systemcenter.page.system'
    $system = $provider.GetCommandItem($systemId).Command
    $menu = $system.GetItems()
    $systemBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.system')
    Assert-Check ($systemBand.Command.GetItems().Count -eq 1 -and $systemBand.Command.GetItems()[0].Command.Id -ceq $systemId -and
        $sections.Command.Id -contains $systemId -and [object]::ReferenceEquals($systemToolsProvider.GetCommandItem($systemId).Command,$system)) 'System menu opens from its provider, Dock band, and System Center overview'
    Assert-Check ((@($menu | Where-Object { !$_.Command }).Title -join '|') -ceq 'Tools|Power|Session|Folders|Maintenance') 'System page ends with Folders then Maintenance'
    $dockMenu = $systemBand.Command.GetItems()[0].MoreCommands
    $terminal = 'Terminal' -cin $dockMenu.Title ? 'Terminal' : 'Windows PowerShell'
    $expectedDockMenu = @(
        'Installed apps'
        if ('Mobility Center' -cin $dockMenu.Title) { 'Mobility Center' }
        'Power Options', 'Event Viewer', 'System', 'Device Manager', 'Network Connections', 'Disk Management', 'Computer Management'
        $terminal, "$terminal (Admin)", '|', 'Task Manager', 'Settings', 'File Explorer', 'Search', 'Run', '|', 'Shut down or sign out', 'Desktop'
    )
    $dockMenuTitles = foreach ($entry in $dockMenu) {
        if ($entry -is [Microsoft.CommandPalette.Extensions.ISeparatorContextItem]) { '|' } else { $entry.Title }
    }
    Assert-Check (($dockMenuTitles -join ';') -ceq ($expectedDockMenu -join ';')) 'System dock follows Win+X command and separator order'
    foreach ($pair in @(@('Task Manager','Task Manager'), @('Settings','Windows Settings'))) {
        $context = $dockMenu | Where-Object Title -ceq $pair[0]
        $pageRow = $menu | Where-Object Title -ceq $pair[1]
        Assert-Check ([object]::ReferenceEquals($context.Command,$pageRow.Command)) "System dock reuses the $($pair[1]) command"
    }
    Assert-Check ([object]::ReferenceEquals(($dockMenu | Where-Object Title -ceq 'Desktop').Command,$showDesktop.Command)) 'System dock reuses Show desktop'
    $shutDownMenu = $dockMenu | Where-Object Title -ceq 'Shut down or sign out'
    $powerRows = @($menu | Where-Object Title -ceq 'Sign out') + @($menu | Where-Object {
        $_.Section -ceq 'Power' -and $_.Command -and $_.Command.GetType().Name -cne 'NoOpCommand'
    })
    $pickerRows = $shutDownMenu.Command.GetItems()
    Assert-Check (($shutDownMenu.MoreCommands.Title -join '|') -ceq ($powerRows.Title -join '|') -and
        ($pickerRows.Title -join '|') -ceq ($powerRows.Title -join '|')) 'Shut down or sign out lists the available power actions in both menu and picker'
    for ($index = 0; $index -lt $powerRows.Count; $index++) {
        Assert-Check ([object]::ReferenceEquals($powerRows[$index].Command,$shutDownMenu.MoreCommands[$index].Command) -and
            [object]::ReferenceEquals($powerRows[$index].Command,$pickerRows[$index].Command)) "System dock shares the System page's $($powerRows[$index].Title) action"
    }
    foreach ($title in 'Windows Settings','Task Manager','This PC','Home folder','Drives','Documents','Pictures','Sleep','Hibernate','Shut down','Restart','Lock','Switch user','Sign out') {
        $row = @($menu | Where-Object Title -ceq $title)
        Assert-Check ($row.Count -eq 1 -and $row[0].Icon -and $provider.GetCommandItem($row[0].Command.Id).Title -ceq $title) "Restore System menu item $title"
    }
    $maintenanceRows = @($menu | Where-Object { $_.Command -and $_.Section -ceq 'Maintenance' })
    $maintenance = @('Restart Windows Explorer') + $homeMaintenance
    $ensureShell = $assembly.GetType('JPSoftworks.SystemCenterExtension.SystemMaintenance').GetMethod('EnsureShellRunning',$static)
    function Test-ShellRecovery([bool] $Requested, [bool] $Present, [bool[]] $WaitResults, [bool] $Expected, [string] $Calls, [string] $Name) {
        $waits = [Collections.Generic.Queue[bool]]::new($WaitResults)
        $events = [Collections.Generic.List[string]]::new()
        $isRunning = [Func[bool]]{ $events.Add('check'); $Present }.GetNewClosure()
        $wait = [Func[bool]]{ $events.Add('wait'); $waits.Dequeue() }.GetNewClosure()
        $start = [Action]{ $events.Add('start') }.GetNewClosure()
        $result = $ensureShell.Invoke($null,@($Requested,$isRunning,$wait,$start))
        Assert-Check ($result -eq $Expected -and ($events -join ',') -ceq $Calls) $Name
    }
    Test-ShellRecovery $false $false @($true) $true 'check,start,wait' 'A missing Explorer shell is started immediately'
    Test-ShellRecovery $true $false @($true) $true 'wait' 'A shell restored by Windows needs no second launch'
    Test-ShellRecovery $true $true @($false) $true 'wait,check' 'A shell that appears at the fallback deadline needs no second launch'
    Test-ShellRecovery $true $false @($false,$true) $true 'wait,check,start,wait' 'Explorer recovery launches a missing shell on the same invocation'
    Test-ShellRecovery $false $false @($false) $false 'check,start,wait' 'Explorer recovery reports a failed launch when the shell never appears'
    Assert-Check (($maintenanceRows.Title -join '|') -ceq ($maintenance -join '|')) 'System menu lists all maintenance commands in order'
    foreach ($row in $maintenanceRows) {
        $restored = $provider.GetCommandItem($row.Command.Id)
        Assert-Check ($row.Icon -and $restored.Title -ceq $row.Title -and $restored.Command.Id -ceq $row.Command.Id) "Restore $($row.Title)"
        $onHome = $row.Title -cin $homeMaintenance
        Assert-Check (($row.Command.Id -cin $homeCommands.Command.Id) -eq $onHome) "Home visibility for $($row.Title)"
        if ($row.Title -cin 'Restart Windows Explorer','Clean temporary files','Reduce memory usage','Reset graphics driver') {
            $confirm = $restored.Command.Invoke()
            Assert-Check ($confirm.Kind -eq 'Confirm' -and $confirm.Args.IsPrimaryCommandCritical -and
                $confirm.Args.PrimaryCommand.Name -ceq $row.Title) "Confirm before $($row.Title)"
        }
    }

    $fixture = [IO.Directory]::CreateTempSubdirectory('SystemCenterCleanup-')
    $temp = $fixture.CreateSubdirectory('Temp')
    $nested = $temp.CreateSubdirectory('Nested')
    $outside = $fixture.CreateSubdirectory('Outside')
    $stale = Join-Path $nested.FullName 'stale.txt'
    $locked = Join-Path $temp.FullName 'locked.txt'
    $recent = Join-Path $temp.FullName 'recent.txt'
    $external = Join-Path $outside.FullName 'external.txt'
    $junction = Join-Path $temp.FullName 'Junction'
    try {
        foreach ($path in $stale, $locked, $recent, $external) {
            [IO.File]::WriteAllText($path, 'fixture')
        }
        foreach ($path in $stale, $locked, $external) {
            [IO.File]::SetLastWriteTimeUtc($path, [DateTime]::UtcNow.AddDays(-8))
        }
        $null = New-Item -ItemType Junction -Path $junction -Target $outside.FullName
        $cleanFolder = $assembly.GetType('JPSoftworks.SystemCenterExtension.TemporaryFiles').GetMethod('CleanFolder', $static)
        $held = [IO.File]::Open($locked, 'Open', 'Read', 'None')
        try {
            $cleanup = $cleanFolder.Invoke($null, @($temp, [DateTime]::UtcNow.AddDays(-7)))
        }
        finally {
            $held.Dispose()
        }
        Assert-Check ($cleanup.Item1 -eq 1 -and $cleanup.Item2 -eq 2 -and ![IO.File]::Exists($stale) -and
            [IO.File]::Exists($locked) -and [IO.File]::Exists($recent) -and [IO.File]::Exists($external)) 'Temp cleanup removes old unlocked files and skips recent files, locked files, and junctions'

        $linkedRoot = $cleanFolder.Invoke($null, @([IO.DirectoryInfo]::new($junction), [DateTime]::UtcNow.AddDays(-7)))
        Assert-Check ($linkedRoot.Item1 -eq 0 -and $linkedRoot.Item2 -eq 1 -and [IO.File]::Exists($external)) 'Temp cleanup rejects a junction as the root'
    }
    finally {
        if ([IO.Directory]::Exists($junction)) { [IO.Directory]::Delete($junction) }
        foreach ($path in $stale, $locked, $recent, $external) { [IO.File]::Delete($path) }
        foreach ($directory in $nested, $temp, $outside, $fixture) { $directory.Delete() }
    }

    $commandCtor = $assembly.GetType('JPSoftworks.SystemCenterExtension.ResultCommand').GetConstructors($flags) | Where-Object { $_.GetParameters().Length -eq 2 }
    $throws = [System.Management.Automation.LanguagePrimitives]::ConvertTo({ throw [IO.IOException]::new('private fixture detail') },$commandCtor.GetParameters()[1].ParameterType)
    $failingCommand = $commandCtor.Invoke(@('Open fixture',$throws))
    $failure = $failingCommand.Invoke()
    Assert-Check ($failure.Kind -eq 'ShowToast' -and $failure.Args.Result.Kind -eq 'KeepOpen' -and
        $failure.Args.Message -ceq "Windows could not complete 'Open fixture'") 'A failed command explains the action and keeps CmdPal open'
    $keepOpenResult = $failure.GetType().GetMethod('KeepOpen',$static).Invoke($null,@())
    $keepOpen = [System.Management.Automation.LanguagePrimitives]::ConvertTo({ $keepOpenResult },$commandCtor.GetParameters()[1].ParameterType)
    $actionItem = $assembly.GetType('JPSoftworks.SystemCenterExtension.SystemCenterListPage').GetMethod('ActionItem',$static)
    $fixtureRow = $actionItem.Invoke($null,@('Fixture','Off','Section','Turn on',$throws,$null,''))
    $fixtureCommand = $fixtureRow.Command
    $updatedRow = $actionItem.Invoke($null,@('Fixture','On','Section','Turn off',$keepOpen,$null,''))
    $updateItem = $assembly.GetType('JPSoftworks.SystemCenterExtension.LiveListItems').GetMethod('UpdateItem',$static)
    $null = $updateItem.Invoke($null,@($fixtureRow,$updatedRow))
    Assert-Check ([object]::ReferenceEquals($fixtureCommand,$fixtureRow.Command) -and $fixtureRow.Subtitle -ceq 'On' -and
        $fixtureCommand.Name -ceq 'Turn off' -and $fixtureCommand.Invoke().Kind -eq 'KeepOpen') 'A live row keeps its command object and invokes the updated action'
    $serviceType = $assembly.GetType('JPSoftworks.SystemCenterExtension.SystemCenterService')
    $explorerInfo = $serviceType.GetMethod('ExplorerStartInfo',$static)
    $mount = 'C:\Volumes\Workspace files\'
    $startInfo = $explorerInfo.Invoke($null,@($mount))
    Assert-Check ([IO.Path]::IsPathFullyQualified($startInfo.FileName) -and $startInfo.ArgumentList.Count -eq 1 -and
        $startInfo.ArgumentList[0] -ceq $mount) 'Explorer receives a mounted folder path with spaces as one argument'

    $drivePage = $provider.GetCommandItem("$systemId.drives").Command
    $drives = $drivePage.GetItems()
    $roots = [IO.Directory]::GetLogicalDrives()
    Assert-Check ($roots.Count -gt 0 -and @($roots | Where-Object { $_ -notin $drives.Title }).Count -eq 0) 'Drives includes every Windows logical drive letter'
    $rootRow = $drives | Where-Object Title -ceq $roots[0] | Select-Object -First 1
    Assert-Check ($provider.GetCommandItem($rootRow.Command.Id).Title -ceq $roots[0] -and
        $null -eq $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.system.drive.invalid')) 'Restore a current drive and reject an unknown drive identity'

    $testService = [Activator]::CreateInstance($serviceType)
    $menuType = $system.GetType()
    $ctor = $menuType.GetConstructors($flags) | Where-Object { $_.GetParameters().Length -eq 2 }
    $dispatched = [Collections.Generic.List[string]]::new()
    $stub = { param($action) $dispatched.Add([string]$action); "Test dispatcher received $action" }.GetNewClosure()
    $dispatch = [System.Management.Automation.LanguagePrimitives]::ConvertTo($stub,$ctor.GetParameters()[1].ParameterType)
    $testMenu = $ctor.Invoke(@($testService,$dispatch))
    $testRows = $testMenu.GetItems()
    $testDockMenu = $menuType.GetMethod('GetDockActions',$flags).Invoke($testMenu,@($showDesktopDockItem))
    $testPowerMenu = $testDockMenu | Where-Object Title -ceq 'Shut down or sign out'
    $updateSystemItems = $menuType.GetMethod('UpdateItems',$flags)
    foreach ($case in @(
        @($false,$false,'Sign out|Shut down|Restart'),
        @($true,$false,'Sign out|Sleep|Shut down|Restart'),
        @($false,$true,'Sign out|Hibernate|Shut down|Restart'),
        @($true,$true,'Sign out|Sleep|Hibernate|Shut down|Restart'))) {
        $capabilities = [ValueTuple]::Create([bool]$case[0],[bool]$case[1])
        $null = $updateSystemItems.Invoke($testMenu,@($capabilities))
        Assert-Check (($testPowerMenu.MoreCommands.Title -join '|') -ceq $case[2]) "System dock updates Sleep ($($case[0])) and Hibernate ($($case[1])) in place"
    }
    $buildSystemRows = $menuType.GetMethod('BuildItems',$flags)
    $systemRowsWithSleepSupport = $buildSystemRows.Invoke($testMenu,@([ValueTuple]::Create($true,$true)))
    foreach ($title in 'Hibernate','Lock','Switch user','Home folder','Drives') {
        $row = $systemRowsWithSleepSupport | Where-Object Title -ceq $title
        Assert-Check ($row -and ($row.Command.GetType().Name -ceq 'NoOpCommand' -or [string]::IsNullOrEmpty($row.Subtitle))) "Available System item $title has no subtitle"
    }
    foreach ($case in @(
        @('Shut down','ShutDown','Close apps and turn off this PC'),
        @('Restart','Restart','Close apps and reboot this PC'),
        @('Sign out','SignOut','Close your apps and log off this account'))) {
        $dispatched.Clear()
        $row = $testRows | Where-Object Title -ceq $case[0]
        $result = $row.Command.Invoke()
        Assert-Check ([string]::IsNullOrEmpty($row.Subtitle) -and $result.Kind -eq 'Confirm' -and !$dispatched.Count -and
            $result.Args.IsPrimaryCommandCritical -and $result.Args.PrimaryCommand.Name -ceq $case[0] -and
            $result.Args.Description -ceq "$($case[2]). Save your work before continuing.") "Confirm consequences before $($case[0])"
        $null = $result.Args.PrimaryCommand.Invoke()
        Assert-Check ($dispatched.Count -eq 1 -and $dispatched[0] -ceq $case[1]) "Confirmed $($case[0]) reaches only its test dispatcher"
    }

    $powerActions = $assembly.GetType('JPSoftworks.SystemCenterExtension.SystemMenuActions')
    $support = $powerActions.GetMethod('SupportedSleepStates',$static)
    $capsType = $support.GetParameters()[0].ParameterType
    $booleanType = $capsType.GetField('AoAc',$flags).FieldType
    $one = $booleanType.GetConstructor($flags,$null,[type[]]@([byte]),$null).Invoke(@([byte]1))
    foreach ($case in @(@('AoAc',$true,0,$false),@('SystemS3',$true,0,$false),@('SystemS4',$false,1,$false),@('SystemS4',$false,2,$true))) {
        $caps = [Activator]::CreateInstance($capsType)
        $capsType.GetField($case[0],$flags).SetValue($caps,$one)
        $capsType.GetField('HiberFilePresent',$flags).SetValue($caps,$one)
        $capsType.GetField('HiberFileType',$flags).SetValue($caps,[byte]$case[2])
        $states = $support.Invoke($null,@($caps))
        Assert-Check ($states.Item1 -eq $case[1] -and $states.Item2 -eq $case[3]) "Power availability for $($case[0]) with hibernation file type $($case[2])"
    }
    $userPage = $provider.GetCommandItem("$systemId.users").Command
    $until = [DateTime]::UtcNow.AddSeconds(5)
    do {
        $userRows = $userPage.GetItems()
        if ('Reading signed-in users...' -notin $userRows.Title) { break }
        Start-Sleep -Milliseconds 30
    } while ([DateTime]::UtcNow -lt $until)
    Assert-Check ($userRows[0].Title -ceq 'Choose a user at sign-in' -and $userRows[1].Title -ceq 'Signed-in users' -and
        $userRows.Count -ge 3 -and 'Reading signed-in users...' -notin $userRows.Title) 'Switch user loads visible sessions or explains unavailable enumeration'
    Assert-Check ('Local users' -cin $userRows.Title -and 'Reading local users...' -notin $userRows.Title) 'Switch user finishes loading its local account section'

    $sessionsType = $assembly.GetType('JPSoftworks.SystemCenterExtension.SystemSessions')
    $localType = $assembly.GetType('JPSoftworks.SystemCenterExtension.LocalUser')
    $sessionType = $assembly.GetType('JPSoftworks.SystemCenterExtension.SignedInSession')
    $local = [Array]::CreateInstance($localType,2)
    $local[0] = [Activator]::CreateInstance($localType,@('alex','Alex Example',[uint32]1009))
    $local[1] = [Activator]::CreateInstance($localType,@('sam','Sam Example',[uint32]1010))
    $sessions = [Array]::CreateInstance($sessionType,2)
    $sessions[0] = [Activator]::CreateInstance($sessionType,@([uint32]1,[Environment]::MachineName,'ALEX',$true,$false))
    $sessions[1] = [Activator]::CreateInstance($sessionType,@([uint32]2,'OTHER-DOMAIN','sam',$false,$true))
    $state = [Activator]::CreateInstance($sessionsType,@($null,$sessions,$local))
    $renderUsers = $userPage.GetType().GetMethod('BuildItems',$flags)
    $rows = $renderUsers.Invoke($userPage,@($state))
    $current = @($rows | Where-Object Title -ceq 'alex')
    Assert-Check ($current.Count -eq 1 -and $current[0].Section -ceq 'Signed-in users' -and
        $current[0].Subtitle -clike 'Your current session*Alex Example' -and 'Local account' -cin $current[0].Tags.Text) 'A signed-in local user appears once with the SAM name as title and full name as secondary text'
    $other = $rows | Where-Object Title -ceq 'sam'
    Assert-Check ($other.Section -ceq 'Local users' -and $other.Subtitle -ceq 'Sam Example' -and
        'OTHER-DOMAIN\sam' -cin $rows.Title) 'Signed-out local users and same-name domain sessions remain distinct'
    $sessionsDenied = [Activator]::CreateInstance($sessionsType,@($null,$null,$local))
    $partial = $renderUsers.Invoke($userPage,@($sessionsDenied))
    Assert-Check ('Windows could not list signed-in users' -cin $partial.Title -and 'alex' -cin $partial.Title -and 'sam' -cin $partial.Title) 'Local users remain visible when session discovery fails'
    $accountsDenied = [Activator]::CreateInstance($sessionsType,@($null,$sessions,$null))
    $partial = $renderUsers.Invoke($userPage,@($accountsDenied))
    Assert-Check ('Windows could not list local users' -cin $partial.Title -and 'ALEX' -cin $partial.Title) 'Local session titles stay short when account discovery fails'
    $switchType = $assembly.GetType('JPSoftworks.SystemCenterExtension.UserSwitch')
    $validate = $switchType.GetMethod('TargetUnavailable',$static)
    $pageCtor = $userPage.GetType().GetConstructors($flags) | Select-Object -First 1
    $seen = [Collections.Generic.List[string]]::new()
    $namedStub = { param($account,$session) $seen.Add("$($account.Rid)/$($session.Id)"); 'Handled by test dispatcher' }.GetNewClosure()
    $namedDispatch = [System.Management.Automation.LanguagePrimitives]::ConvertTo($namedStub,$pageCtor.GetParameters()[2].ParameterType)
    $chooseStub = [System.Management.Automation.LanguagePrimitives]::ConvertTo({throw 'Unexpected generic chooser'},$pageCtor.GetParameters()[1].ParameterType)
    $fakeUsers = $pageCtor.Invoke(@($testService,$chooseStub,$namedDispatch))
    try {
        $fakeRows = $renderUsers.Invoke($fakeUsers,@($state))
        $null = ($fakeRows | Where-Object Title -ceq 'sam').Command.Invoke()
        $null = ($fakeRows | Where-Object Title -ceq 'OTHER-DOMAIN\sam').Command.Invoke()
        Assert-Check (($seen -join ',') -ceq '1010/,/2') 'Picking two accounts with the same short name dispatches the selected RID or session ID'
    } finally { $fakeUsers.Dispose() }
    $shadow = [Activator]::CreateInstance($localType,@('sam','Sam Example',[uint32]2001))
    $reused = [Activator]::CreateInstance($sessionType,@([uint32]2,'ANOTHER-DOMAIN','sam',$false,$true))
    Assert-Check ($current[0].Command.GetType().Name -ceq 'NoOpCommand' -and
        $other.Command.Name -ceq 'Go to sign-in' -and ($rows | Where-Object Title -ceq 'OTHER-DOMAIN\sam').Command.Name -ceq 'Go to sign-in') 'Only other eligible users offer named sign-in'
    Assert-Check ($null -eq $validate.Invoke($null,@($state,$local[1],$null)) -and
        $null -eq $validate.Invoke($null,@($state,$null,$sessions[1]))) 'A signed-out local user and a disconnected domain session have independent targets'
    Assert-Check ($validate.Invoke($null,@($state,$shadow,$null)) -and $validate.Invoke($null,@($state,$null,$reused)) -and
        $validate.Invoke($null,@($state,$local[0],$null))) 'Recreated accounts, reused sessions and the current account cannot trigger a switch'
    $selfSession = [Activator]::CreateInstance($sessionType,@([uint32]9,[Environment]::MachineName,'alex',$false,$true))
    $noCaller = [Activator]::CreateInstance($sessionsType,@($null,[Array]::CreateInstance($sessionType,0),$local))
    Assert-Check ($validate.Invoke($null,@($state,$local[0],$selfSession)) -and $validate.Invoke($null,@($noCaller,$local[0],$null))) 'A second session belonging to the caller or an incomplete current session cannot switch users'
    $uncertain = $sessions.Clone()
    $uncertain[0] = [Activator]::CreateInstance($sessionType,@([uint32]1,$null,'sam',$true,$false))
    $unknownOwner = [Activator]::CreateInstance($sessionsType,@($null,$uncertain,$local))
    Assert-Check ($validate.Invoke($null,@($unknownOwner,$null,$sessions[1])) -and $validate.Invoke($null,@($unknownOwner,$local[1],$null))) 'A missing caller domain blocks ambiguous same-name targets'
    $policy = [Activator]::CreateInstance($sessionsType,@('Switching users is disabled by Windows policy.',$sessions,$local))
    $policyRows = $renderUsers.Invoke($userPage,@($policy))
    Assert-Check (($policyRows | Where-Object Title -ceq 'sam').Command.GetType().Name -ceq 'NoOpCommand' -and
        $validate.Invoke($null,@($policy,$local[1],$null)) -like '*disabled*') 'Switch restrictions apply to the row and its execution'
    $unlistedSession = [Activator]::CreateInstance($sessionType,@([uint32]8,[Environment]::MachineName,'hidden',$false,$true))
    Assert-Check ($validate.Invoke($null,@($accountsDenied,$null,$unlistedSession)) -and
        $validate.Invoke($null,@($sessionsDenied,$local[1],$null))) 'Missing session or local identity data cannot authorize a named handoff'
    $protected = [Activator]::CreateInstance($sessionsType,@($null,$sessions,$local))
    $sessionsType.GetProperty('AllowLocalTile',$flags).SetValue($protected,$false)
    Assert-Check ($validate.Invoke($null,@($protected,$local[1],$null)) -and
        $null -eq $validate.Invoke($null,@($protected,$null,$sessions[1]))) 'Local tile enumeration policy leaves the verified disconnected session available'
    $sessionsType.GetProperty('AllowLocalTile',$flags).SetValue($protected,$true)
    $sessionsType.GetProperty('AllowSessionSwitch',$flags).SetValue($protected,$false)
    Assert-Check ($validate.Invoke($null,@($protected,$null,$sessions[1])) -and $null -eq $validate.Invoke($null,@($protected,$local[1],$null))) 'A connected-user restriction preserves an allowed signed-out local tile'
    $sessionsType.GetProperty('AllowSessionSwitch',$flags).SetValue($protected,$true)
    $sessionsType.GetProperty('AllowNamedSwitch',$flags).SetValue($protected,$false)
    Assert-Check ($null -ne $validate.Invoke($null,@($protected,$null,$sessions[1]))) 'Account privacy policy disables named session actions'

    if ($TestSignInHint) {
        $testPath = 'Software\SystemCenterExtension-Smoke-' + [Guid]::NewGuid().ToString('N')
        $testKey = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($testPath,$true,[Microsoft.Win32.RegistryOptions]::Volatile)
        try {
            $withHint = $switchType.GetMethod('WithSignInHint',$static)
            $sid = 'S-1-5-21-1-2-3-1010'
            $previous = 'S-1-5-21-1-2-3-1011'
            $refuse = [Func[string]]{ 'Session stayed open' }
            $errorText = $withHint.Invoke($null,@($testKey,$sid,$refuse,$null))
            Assert-Check ($errorText -ceq 'Session stayed open' -and $testKey.GetValueNames().Count -eq 0) 'A refused switch restores a previously empty hint'
            $testKey.SetValue('Enabled',0)
            $testKey.SetValue('UserSID',$previous)
            $null = $withHint.Invoke($null,@($testKey,$sid,$refuse,$null))
            Assert-Check ($testKey.GetValue('Enabled') -eq 0 -and $testKey.GetValue('UserSID') -ceq $previous) 'A refused switch restores the previous selected account and flag'
            $replace = [Func[string]]{ $testKey.SetValue('UserSID','other choice'); 'Session stayed open' }
            $null = $withHint.Invoke($null,@($testKey,$sid,$replace,$null))
            Assert-Check ($testKey.GetValue('UserSID') -ceq 'other choice') 'Rollback preserves another picker selection'
            $testKey.SetValue('Enabled','unknown')
            $never = [Func[string]]{ throw 'Unexpected dispatch' }
            $errorText = $withHint.Invoke($null,@($testKey,$sid,$never,$null))
            Assert-Check ($errorText -and $testKey.GetValue('Enabled') -ceq 'unknown' -and $testKey.GetValue('UserSID') -ceq 'other choice') 'An unknown Windows hint format leaves the session and hint untouched'
            $testKey.SetValue('Enabled',0)
            $failureArgs = [object[]]@($testKey,$sid,[Func[string]]{ throw [EntryPointNotFoundException]::new() },$null)
            $errorText = $withHint.Invoke($null,$failureArgs)
            Assert-Check ($errorText -and $null -eq $failureArgs[3] -and $testKey.GetValue('Enabled') -eq 0 -and
                $testKey.GetValue('UserSID') -ceq 'other choice') 'A throwing native dispatcher rolls back the hint and keeps the session open'
            $closeKey = [Func[string]]{ $testKey.Dispose(); 'Session stayed open' }
            $failureArgs = [object[]]@($testKey,$sid,$closeKey,$null)
            $errorText = $withHint.Invoke($null,$failureArgs)
            Assert-Check ($errorText -like '*could not clear*' -and $null -ne $failureArgs[3]) 'Failed rollback retains its ownership for a later retry'
            $testKey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($testPath,$true)
            $retryRestore = $failureArgs[3].GetType().GetMethod('RestoreIfOwned',$flags)
            $null = $retryRestore.Invoke($failureArgs[3],@($testKey))
            Assert-Check ($testKey.GetValue('Enabled') -eq 0 -and $testKey.GetValue('UserSID') -ceq 'other choice') 'A later rollback retry restores both previous values'
            $accept = [Func[string]]{ if ($testKey.GetValue('Enabled') -ne 1 -or $testKey.GetValue('UserSID') -cne $sid) {throw 'Wrong identity before dispatch'}; [System.Management.Automation.Language.NullString]::Value }
            $hintArgs = [object[]]@($testKey,$sid,$accept,$null)
            $errorText = $withHint.Invoke($null,$hintArgs)
            Assert-Check ($null -eq $errorText -and $testKey.GetValue('UserSID') -ceq $sid -and $testKey.GetValue('Enabled') -eq 1) 'An accepted switch leaves the requested account hint for Windows'
            $restoreHint = $hintArgs[3].GetType().GetMethod('RestoreIfOwned',$flags)
            $null = $restoreHint.Invoke($hintArgs[3],@($testKey))
            Assert-Check ($testKey.GetValue('UserSID') -ceq 'other choice' -and $testKey.GetValue('Enabled') -eq 0) 'Returning to the original session clears an unconsumed owned hint'
        } finally {
            $testKey.Dispose()
            [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($testPath)
        }
    }

    $same = $sessionsType.GetMethod('SameAs',$flags)
    $copy = [Activator]::CreateInstance($sessionsType,@($null,$sessions,$local.Clone()))
    $updated = [Array]::CreateInstance($localType,1)
    $updated[0] = $local[1]
    $changed = [Activator]::CreateInstance($sessionsType,@($null,$sessions,$updated))
    Assert-Check ($same.Invoke($state,@($copy)) -and !$same.Invoke($state,@($changed))) 'A local account list change refreshes the submenu even when sessions stay the same'

    $include = $assembly.GetType('JPSoftworks.SystemCenterExtension.LocalUserAccounts').GetMethod('Include',$static)
    $flagsType = $include.GetParameters()[2].ParameterType
    foreach ($case in @(@('Alex',1001,0,$true),@('Alex',1001,2,$false),@('Renamed administrator',500,0,$true),
            @('Renamed managed account',503,0,$false),@('Renamed utility account',504,0,$false),@('WSIAccount',1001,0,$false))) {
        $visible = $include.Invoke($null,@($case[0],[uint32]$case[1],[Enum]::ToObject($flagsType,[uint32]$case[2]),$null))
        Assert-Check ($visible -eq $case[3]) "Local account visibility for RID $($case[1]), flags $($case[2]), and name $($case[0])"
    }
    $normalFlags = [Enum]::ToObject($flagsType,[uint32]0)
    Assert-Check (!$include.Invoke($null,@('alex',[uint32]1001,$normalFlags,[int]0)) -and
        $include.Invoke($null,@('alex',[uint32]1001,$normalFlags,[int]1)) -and
        $include.Invoke($null,@('alex',[uint32]1001,$normalFlags,$null))) 'Local account visibility honors hidden, explicitly shown and unconfigured sign-in entries'
    $latePage = ($testRows | Where-Object Title -ceq 'Switch user').Command
    $liveType = $latePage.GetType().BaseType
    $update = $liveType.GetMethod('QueueRefresh',$flags)
    $reading = $liveType.GetField('_reading',$flags)
    # Model a host that received loading rows before it subscribed.
    $liveType.GetField('_opened',$flags).SetValue($latePage,1)
    $null = $update.Invoke($latePage,@())
    $until = [DateTime]::UtcNow.AddSeconds(5)
    while ($reading.GetValue($latePage) -and [DateTime]::UtcNow -lt $until) { Start-Sleep -Milliseconds 10 }
    $signal = [Threading.ManualResetEventSlim]::new()
    $releaseRead = [Threading.ManualResetEventSlim]::new()
    $notifications = [Threading.SemaphoreSlim]::new(0)
    $eventInfo = $latePage.GetType().GetEvent('ItemsChanged')
    $parameters = foreach ($p in $eventInfo.EventHandlerType.GetMethod('Invoke').GetParameters()) {
        [Linq.Expressions.Expression]::Parameter($p.ParameterType,$p.Name)
    }
    $set = [Linq.Expressions.Expression]::Call([Linq.Expressions.Expression]::Constant($signal),$signal.GetType().GetMethod('Set'))
    $waitForRelease = [Linq.Expressions.Expression]::Call([Linq.Expressions.Expression]::Constant($releaseRead),
        $releaseRead.GetType().GetMethod('Wait', [type[]]@([int])), [Linq.Expressions.Expression]::Constant(5000))
    $count = [Linq.Expressions.Expression]::Call([Linq.Expressions.Expression]::Constant($notifications),
        $notifications.GetType().GetMethod('Release', [type[]]@()))
    $body = [Linq.Expressions.Expression]::Block([Linq.Expressions.Expression[]]@($set, $waitForRelease, $count, [Linq.Expressions.Expression]::Empty()))
    $handler = [Linq.Expressions.Expression]::Lambda($eventInfo.EventHandlerType,$body,[Linq.Expressions.ParameterExpression[]]$parameters).Compile()
    $eventInfo.AddEventHandler($latePage,$handler)
    try {
        $null = $update.Invoke($latePage,@())
        Assert-Check ($signal.Wait(3000)) 'A late-subscribing host receives the pending user list without reopening the submenu'
        for ($i = 0; $i -lt 8; $i++) { $null = $update.Invoke($latePage,@()) }
        $releaseRead.Set()
        $twoReads = $notifications.Wait(5000) -and $notifications.Wait(5000)
        $until = [DateTime]::UtcNow.AddSeconds(5)
        while ($reading.GetValue($latePage) -and [DateTime]::UtcNow -lt $until) { Start-Sleep -Milliseconds 10 }
        Assert-Check ($twoReads -and !$reading.GetValue($latePage) -and $notifications.CurrentCount -eq 0 -and
            'Reading signed-in users...' -notin $latePage.GetItems().Title) 'Refreshes during a live read produce exactly one follow-up read'
    } finally {
        $releaseRead.Set()
        $eventInfo.RemoveEventHandler($latePage,$handler)
        $latePage.Dispose()
        $signal.Dispose()
        $releaseRead.Dispose()
        $notifications.Dispose()
    }
    $restricted = $userPage.GetType().GetMethod('ChooseUserItem',$flags).Invoke($userPage,@('Switching users is disabled by Windows policy.'))
    Assert-Check ($restricted.Command.GetType().Name -ceq 'NoOpCommand' -and $restricted.Subtitle -like '*disabled*') 'Switch user explains Windows restrictions and disables the chooser'

    $battery = $assembly.GetType('JPSoftworks.SystemCenterExtension.BluetoothBattery')
    $percent = $battery.GetMethod('Percent',$static)
    Assert-Check ($percent.Invoke($null,@([byte]0)) -eq 0 -and $percent.Invoke($null,@([byte]100)) -eq 100) 'Bluetooth battery accepts empty and full readings'
    Assert-Check ($null -eq $percent.Invoke($null,@([byte]101)) -and $null -eq $percent.Invoke($null,@([byte]255)) -and
        $null -eq $percent.Invoke($null,@($null))) 'Missing and unknown Windows battery values produce no percentage'
    $choose = $battery.GetMethod('SelectLevel',$static)
    Assert-Check ($choose.Invoke($null,@([int[]]@(85),[int[]]@(80,85))) -eq 85) 'Bluetooth battery prefers a matching transport on a dual-mode device'
    Assert-Check ($choose.Invoke($null,@([int[]]@(),[int[]]@(80,80))) -eq 80 -and
        $null -eq $choose.Invoke($null,@([int[]]@(),[int[]]@(80,85))) -and
        $null -eq $choose.Invoke($null,@([int[]]@(70,75),[int[]]@(70,75)))) 'Ambiguous battery reports are omitted'
    $nodeTransport = $battery.GetMethod('IsLowEnergyNode',$static)
    Assert-Check ($nodeTransport.Invoke($null,@('BTHLEDEVICE\x')) -eq $true -and $nodeTransport.Invoke($null,@('BTHHFENUM\x')) -eq $false -and
        $null -eq $nodeTransport.Invoke($null,@('HID\x'))) 'Bluetooth battery sources recognize LE and hands-free children and preserve unknown provenance'
    $deviceType = $assembly.GetType('JPSoftworks.SystemCenterExtension.BluetoothDeviceSnapshot')
    $deviceKind = $deviceType.GetProperty('Kind',$flags)
    $classifyDevice = $assembly.GetType('JPSoftworks.SystemCenterExtension.BluetoothDevices').GetMethod('Classify',$static)
    $btPageType = $assembly.GetType('JPSoftworks.SystemCenterExtension.BluetoothPage')
    $btState = $assembly.GetType('JPSoftworks.SystemCenterExtension.BluetoothLoadState')
    $btStatus = $assembly.GetType('JPSoftworks.SystemCenterExtension.BluetoothStatusSnapshot')
    $access = [Enum]::Parse($assembly.GetType('JPSoftworks.SystemCenterExtension.BluetoothAccessState'),'Unknown')
    $emptyDevices = [Array]::CreateInstance($deviceType,0)
    $snapshot = [Activator]::CreateInstance($btStatus,@($true,$true,$true,'Radio',$access,$emptyDevices,$emptyDevices,
        [Enum]::Parse($btState,'Ready'),[Enum]::Parse($btState,'Loading'),$false,$false))
    $btMessage = $btPageType.GetMethod('DeviceListMessage',$static)
    Assert-Check ($btMessage.Invoke($null,@($snapshot,$true)) -like 'No paired*' -and
        $btMessage.Invoke($null,@($snapshot,$false)) -like 'Looking for nearby*') 'Known device completion is independent of nearby discovery'

    $sharedId = [Guid]::NewGuid()
    $connectedRows = [Array]::CreateInstance($deviceType,3)
    foreach ($i in 0..2) {
        $container = if ($i -lt 2) { $sharedId } else { [Guid]::Empty }
        $connectedRows[$i] = [Activator]::CreateInstance($deviceType,@("endpoint$i",'Sample','Classic','Connected',$true,$true,$container,$null))
    }
    $connected = [Activator]::CreateInstance($btStatus,@($true,$true,$true,'Radio',$access,$connectedRows,$emptyDevices,
        [Enum]::Parse($btState,'Ready'),[Enum]::Parse($btState,'Ready'),$false,$false))
    Assert-Check ($btStatus.GetProperty('ConnectedCount',$flags).GetValue($connected) -eq 2) 'The dock counts dual-transport devices once and supports endpoints without a container'

    $btService = $provider.GetType().GetField('_service',$flags).GetValue($provider)
    for ($attempt = 0; $attempt -lt 100; $attempt++) {
        $radio = $btService.GetBluetoothStatus($null,$false)
        $homeToggle = $connectivityProvider.TopLevelCommands() | Where-Object Title -ceq 'Toggle Bluetooth'
        $bluetoothSubtitle = if ($radio.IsOn) { 'On' } else { 'Off' }
        if (!$radio.CheckingRadio -and ([bool]$homeToggle -eq $radio.CanToggle) -and
            (!$homeToggle -or $homeToggle.Subtitle -ceq $bluetoothSubtitle)) { break }
        Start-Sleep -Milliseconds 100
    }
    Assert-Check (!$radio.CheckingRadio -and ([bool]$homeToggle -eq $radio.CanToggle) -and
        $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.bluetooth.toggle').Command.PSObject.Methods['Invoke']) 'Home advertises the Bluetooth toggle according to radio availability and can restore its pin'
    Assert-Check (!$homeToggle -or $homeToggle.Subtitle -ceq $bluetoothSubtitle) 'Home Bluetooth subtitle matches the current radio state'
    $isolatedPage = [Activator]::CreateInstance($btPageType,$flags,$null,@($btService,$null),$null)
    $buildBtRows = $btPageType.GetMethod('BuildItems',$flags)
    $bluetoothOn = $buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -ceq 'Turn Bluetooth off'
    Assert-Check ($bluetoothOn.Section -ceq 'Actions' -and $bluetoothOn.Subtitle -ceq 'On' -and
        $bluetoothOn.Command.Name -ceq 'Turn off') 'Bluetooth page shows the current radio state on its toggle row'
    $bluetoothAction = $bluetoothOn.Command
    $offSnapshot = $btStatus.GetMethod('<Clone>$').Invoke($snapshot,@())
    $offSnapshot.IsOn = $false
    $bluetoothOff = $buildBtRows.Invoke($isolatedPage,@($offSnapshot)) | Where-Object Title -ceq 'Turn Bluetooth on'
    Assert-Check ([object]::ReferenceEquals($bluetoothOn,$bluetoothOff) -and
        [object]::ReferenceEquals($bluetoothAction,$bluetoothOff.Command) -and $bluetoothOff.Subtitle -ceq 'Off' -and
        $bluetoothOff.Command.Name -ceq 'Turn on' -and
        [IO.Path]::GetFileName($bluetoothOff.Icon.Light.Icon) -ceq 'Bluetooth-Unchecked-Light.svg' -and
        [IO.Path]::GetFileName($bluetoothOff.Icon.Dark.Icon) -ceq 'Bluetooth-Unchecked-Dark.svg') 'Turning Bluetooth off updates the existing row and its unchecked icon'
    $offSnapshot.CanToggle = $false
    $bluetoothStatusRow = $buildBtRows.Invoke($isolatedPage,@($offSnapshot)) | Where-Object Title -ceq 'Bluetooth radio'
    Assert-Check ([object]::ReferenceEquals($bluetoothOff,$bluetoothStatusRow) -and
        $bluetoothStatusRow.Command.GetType().Name -ceq 'NoOpCommand' -and
        [IO.Path]::GetFileName($bluetoothStatusRow.Icon.Light.Icon) -ceq 'Bluetooth-Off-Light.svg' -and
        [IO.Path]::GetFileName($bluetoothStatusRow.Icon.Dark.Icon) -ceq 'Bluetooth-Off-Dark.svg') 'A confirmed Bluetooth off state uses the slashed icon even when controls are unavailable'
    $unreadBluetooth = $btStatus.GetMethod('<Clone>$').Invoke($offSnapshot,@())
    $unreadBluetooth.RadioReadFailed = $true
    $unknownBluetoothRow = $buildBtRows.Invoke($isolatedPage,@($unreadBluetooth)) | Where-Object Title -ceq 'Bluetooth radio'
    Assert-Check ($unknownBluetoothRow.Icon.Light.Icon -ceq [string][char]0xEC41 -and
        $unknownBluetoothRow.Icon.Dark.Icon -ceq [string][char]0xEC41) 'An unreadable Bluetooth state uses the plain Bluetooth glyph'
    $single = [Array]::CreateInstance($deviceType,1)
    foreach ($case in @(@($true,80,'80%'),@($true,0,'0%'),@($false,0,$null),@($true,$null,$null))) {
        $single[0] = [Activator]::CreateInstance($deviceType,@('id','Sample','Classic','Paired',$case[0],$true,[Guid]::Empty,$case[1]))
        $snapshot.Devices = $single
        $deviceTags = ($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Sample').Tags
        if ($null -eq $case[2]) {
            Assert-Check ($deviceTags.Count -eq 0) "No list battery tag when connected=$($case[0]) and reading=$($case[1])"
        } else {
            Assert-Check ($deviceTags.Count -eq 1 -and $deviceTags[0].Text -ceq $case[2] -and $deviceTags[0].Icon) "Bluetooth tag displays $($case[2])"
        }
    }

    $ordered = [Array]::CreateInstance($deviceType,2)
    $ordered[0] = [Activator]::CreateInstance($deviceType,@('z','Zebra','Classic','Connected',$true,$true,[Guid]::Empty,90))
    $ordered[1] = [Activator]::CreateInstance($deviceType,@('a','Alpha','Classic','Paired',$false,$true,[Guid]::Empty,$null))
    $snapshot.Devices = $ordered
    $before = @($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -in 'Alpha','Zebra')
    $ordered[0] = $deviceType.GetMethod('<Clone>$').Invoke($ordered[0],@())
    $ordered[0].IsConnected = $false
    $ordered[0].Subtitle = 'Paired'
    $after = @($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -in 'Alpha','Zebra')
    Assert-Check (($before.Title -join ',') -ceq 'Alpha,Zebra' -and ($after.Title -join ',') -ceq 'Alpha,Zebra' -and
        [object]::ReferenceEquals($before[1],$after[1]) -and $after[1].Subtitle -ceq 'Paired - Classic' -and
        $after[1].Tags.Count -eq 0) 'Paired Bluetooth rows keep their name order and identity when a device disconnects'

    $dual = [Array]::CreateInstance($deviceType,2)
    $dual[0] = [Activator]::CreateInstance($deviceType,@('classic','Eos','Classic','Paired, nearby',$false,$true,$sharedId,80))
    $dual[1] = [Activator]::CreateInstance($deviceType,@('le','Eos','Low Energy','Paired, nearby',$false,$true,$sharedId,85))
    $single[0] = $dual[1]
    $snapshot.Devices = $single
    $leRow = $buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos'
    $deviceSettings = $leRow.MoreCommands | Where-Object Title -ceq 'Settings'
    Assert-Check ($leRow.Command.Name -ceq 'Device options' -and $leRow.Command.Title -ceq 'Eos' -and
        $deviceSettings.Command.Name -ceq 'Bluetooth settings') 'Bluetooth command bar labels stay separate from the device and menu titles'
    Assert-Check ($leRow.Icon.Dark.Icon -ceq [string][char]0xEC41) 'A Bluetooth device without type metadata uses the Bluetooth glyph'
    $classOfDevice = [Collections.Generic.Dictionary[string,object]]::new()
    $classOfDevice['System.Devices.Aep.Bluetooth.Cod.Major'] = [ushort]4
    $classOfDevice['System.Devices.Aep.Bluetooth.Cod.Minor'] = [ushort]1
    $deviceKind.SetValue($dual[0],$classifyDevice.Invoke($null,@($classOfDevice,$false)))
    $snapshot.Devices = $dual
    $eosRows = @($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos')
    Assert-Check ($eosRows.Count -eq 1 -and [object]::ReferenceEquals($leRow,$eosRows[0]) -and $eosRows[0].Subtitle -ceq 'Paired, nearby - Classic + Low Energy' -and
        $eosRows[0].Tags.Count -eq 0) 'Disconnected Eos keeps one row without a battery tag when its second transport arrives'
    Assert-Check ([object]::ReferenceEquals($leRow,$eosRows[0]) -and $leRow.Icon.Dark.Icon -ceq [string][char]0xE95B -and
        $leRow.Command.Icon.Dark.Icon -ceq $leRow.Icon.Dark.Icon) 'Classic headset metadata updates the existing dual-mode row and details icon'
    $details = $leRow.Command.GetType().GetMethod('BuildItems',$flags)
    $detailRows = $details.Invoke($leRow.Command,@($snapshot))
    Assert-Check (($detailRows | Where-Object Title -eq 'Classic').Subtitle -ceq 'Not connected - 80% last known' -and
        ($detailRows | Where-Object Title -eq 'Low Energy').Subtitle -ceq 'Not connected - 85% last known') 'Eos details preserve both labeled battery readings'
    $lowEnergyDetail = $detailRows | Where-Object Title -ceq 'Low Energy'
    $dual[1] = $deviceType.GetMethod('<Clone>$').Invoke($dual[1],@())
    $dual[1].IsConnected = $true
    $row = $buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos'
    Assert-Check ($row.Tags[0].Text -ceq '85%' -and !$row.Tags[0].ToolTip.Contains('80%')) 'A connected transport takes precedence over a stale battery reading'
    $liveDetail = $details.Invoke($leRow.Command,@($snapshot)) | Where-Object Title -ceq 'Low Energy'
    Assert-Check ([object]::ReferenceEquals($lowEnergyDetail,$liveDetail) -and $lowEnergyDetail.Subtitle -ceq 'Connected - 85%') 'Bluetooth transport status updates its existing detail row'
    $dual[0] = $deviceType.GetMethod('<Clone>$').Invoke($dual[0],@())
    $dual[1] = $deviceType.GetMethod('<Clone>$').Invoke($dual[1],@())
    $unknownSource = $deviceType.GetProperty('ContainerBatteryPercent',$flags)
    $dual[1].BatteryPercent = $null
    $unknownSource.SetValue($dual[1],85)
    $row = $buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos'
    $detailRows = $details.Invoke($leRow.Command,@($snapshot))
    Assert-Check ($row.Tags.Count -eq 0 -and ($detailRows | Where-Object Title -eq 'Device battery').Subtitle -like '85%*transport unspecified*' -and
        ($detailRows | Where-Object Title -eq 'Low Energy').Subtitle -eq 'Connected') 'An unattributed device reading stays in details without borrowing a transport'
    $unknownSource.SetValue($dual[1],$null)
    $dual[1].BatteryPercent = 85
    $dual[0].IsConnected = $true
    $row = $buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos'
    Assert-Check ($row.Tags.Count -eq 1 -and $row.Tags[0].Text -ceq ('80' + [char]0x2013 + '85%')) 'Different connected Eos readings fit in one battery tag'
    $dual[1] = $deviceType.GetMethod('<Clone>$').Invoke($dual[1],@())
    $dual[1].BatteryPercent = 80
    $row = $buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos'
    Assert-Check ($row.Tags[0].Text -ceq '80%') 'Matching connected readings use a single percentage'
    $dual[0] = $deviceType.GetMethod('<Clone>$').Invoke($dual[0],@())
    $dual[1] = $deviceType.GetMethod('<Clone>$').Invoke($dual[1],@())
    $dual[0].IsConnected = $false
    $dual[1].BatteryPercent = $null
    $row = $buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos'
    Assert-Check ($row.Tags.Count -eq 0) 'A connected transport with no reading cannot make another reading current'
    $single[0] = $dual[0]
    $snapshot.Devices = $single
    $detailRows = $details.Invoke($leRow.Command,@($snapshot))
    Assert-Check (($detailRows | Where-Object Title -eq 'Battery').Subtitle -ceq '80% last known') 'Open Eos details survive loss of the original transport'
    $dual[1] = $deviceType.GetMethod('<Clone>$').Invoke($dual[1],@())
    $dual[1].IsPaired = $false
    $nearbyEos = [Array]::CreateInstance($deviceType,1)
    $nearbyEos[0] = $dual[1]
    $snapshot.NewDevices = $nearbyEos
    $hiddenRows = $buildBtRows.Invoke($isolatedPage,@($snapshot))
    Assert-Check ('New Devices' -notin $hiddenRows.Section -and 'Find nearby devices' -in $hiddenRows.Title -and
        ($hiddenRows | Where-Object Title -eq 'Eos').Subtitle -ceq 'Paired, nearby - Classic') 'Nearby results do not affect the default paired Bluetooth list'
    $showNearby = $btPageType.GetField('_showNearby',$flags)
    $showNearby.SetValue($isolatedPage,$true)
    $eosRows = @($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos')
    Assert-Check ($eosRows.Count -eq 1 -and $eosRows[0].Section -eq 'Devices' -and $eosRows[0].Subtitle -like 'Connected*Low Energy') 'A paired device absorbs a nearby transport of the same physical device'
    $single[0] = $deviceType.GetMethod('<Clone>$').Invoke($dual[0],@())
    $nearbyEos[0] = $deviceType.GetMethod('<Clone>$').Invoke($dual[1],@())
    $single[0].ContainerId = [Guid]::Empty
    $nearbyEos[0].ContainerId = [Guid]'00000000-0000-0000-ffff-ffffffffffff'
    $eosRows = @($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos')
    Assert-Check ($eosRows.Count -eq 2) 'Same-name endpoints with placeholder containers remain separate'
    $snapshot.NewDevices = $emptyDevices
    $detailRows = $details.Invoke($leRow.Command,@($snapshot))
    Assert-Check (($detailRows | Where-Object Title -eq 'Battery').Subtitle -ceq '80% last known') 'Open device details tolerate a temporarily missing container ID'
    $fallbackDetail = ($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Eos').Command
    $single[0] = $dual[0]
    $detailRows = $details.Invoke($fallbackDetail,@($snapshot))
    $single[0] = $dual[1]
    $detailRows = $details.Invoke($fallbackDetail,@($snapshot))
    Assert-Check (($detailRows | Where-Object Title -eq 'Technology').Subtitle -eq 'Low Energy') 'Endpoint-only details adopt a container and follow a surviving transport'

    $paired = [Array]::CreateInstance($deviceType,1)
    $paired[0] = [Activator]::CreateInstance($deviceType,@('paired','Headset','Classic','Connected',$true,$true,$sharedId,80))
    $nearby = [Array]::CreateInstance($deviceType,1)
    $nearby[0] = [Activator]::CreateInstance($deviceType,@('nearby','Speaker','Low Energy','Detected',$false,$false,[Guid]::Empty,$null))
    $appearance = [Collections.Generic.Dictionary[string,object]]::new()
    $appearance['System.Devices.Aep.Bluetooth.Le.Appearance.Category'] = [ushort]0x21
    $appearance['System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory'] = [ushort]1
    $deviceKind.SetValue($nearby[0],$classifyDevice.Invoke($null,@($appearance,$true)))
    $snapshot.Devices = $paired
    $initial = ($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Headset')
    $initialTag = $initial.Tags[0]
    $snapshot.NewDevices = $nearby
    $nearbyRows = $buildBtRows.Invoke($isolatedPage,@($snapshot))
    $nearbySpeaker = $nearbyRows | Where-Object Title -eq 'Speaker'
    Assert-Check ($nearbySpeaker.Section -ceq 'New Devices' -and $nearbySpeaker.Icon.Dark.Icon -ceq [string][char]0xE7F5) 'LE speaker metadata sets the icon on a nearby device row'
    $again = $nearbyRows | Where-Object Title -eq 'Headset'
    Assert-Check ([object]::ReferenceEquals($initial,$again) -and [object]::ReferenceEquals($initialTag,$again.Tags[0]) -and
        $again.Subtitle -eq 'Connected - Classic' -and $again.Tags.Count -eq 1) 'Nearby arrivals preserve an unchanged paired row and battery tag'
    $paired[0] = $deviceType.GetMethod('<Clone>$').Invoke($paired[0],@())
    $paired[0].BatteryPercent = 75
    $updated = ($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Headset')
    Assert-Check ([object]::ReferenceEquals($initial,$updated) -and $updated.Tags.Count -eq 1 -and $updated.Tags[0].Text -ceq '75%') 'A new battery reading updates the same Bluetooth row'
    $paired[0] = $deviceType.GetMethod('<Clone>$').Invoke($paired[0],@())
    $paired[0].BatteryPercent = $null
    $cleared = ($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Headset')
    Assert-Check ([object]::ReferenceEquals($initial,$cleared) -and $cleared.Tags.Count -eq 0) 'Clearing a battery reading removes only its tag'
    $snapshot.Devices = $emptyDevices
    $null = $buildBtRows.Invoke($isolatedPage,@($snapshot))
    $snapshot.Devices = $paired
    $returned = ($buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Headset')
    Assert-Check (![object]::ReferenceEquals($initial,$returned)) 'The Bluetooth page releases rows that have disappeared'
    $hideNearby = $buildBtRows.Invoke($isolatedPage,@($snapshot)) | Where-Object Title -eq 'Hide nearby devices'
    $null = $hideNearby.Command.Invoke()
    $hiddenRows = $buildBtRows.Invoke($isolatedPage,@($snapshot))
    Assert-Check ('Speaker' -notin $hiddenRows.Title -and 'New Devices' -notin $hiddenRows.Section -and
        [object]::ReferenceEquals($returned,($hiddenRows | Where-Object Title -eq 'Headset'))) 'Hiding nearby results preserves the paired Bluetooth rows'

    $mergeNearby = $assembly.GetType('JPSoftworks.SystemCenterExtension.BluetoothDiscovery').GetMethod('IncludeUnconfirmed',$static)
    $pending = [Activator]::CreateInstance($mergeNearby.GetParameters()[0].ParameterType)
    $pending.Add('nearby',$nearby[0])
    $waiting = $mergeNearby.Invoke($null,@($pending,$emptyDevices))
    $observed = $mergeNearby.Invoke($null,@($pending,$nearby))
    $removed = $mergeNearby.Invoke($null,@($pending,$emptyDevices))
    Assert-Check ($waiting.Count -eq 1 -and $observed.Count -eq 1 -and $removed.Count -eq 0) 'A nearby rescan retains pending devices and respects a later removal'

    $discoveryType = $assembly.GetType('JPSoftworks.SystemCenterExtension.BluetoothDiscovery')
    $carry = $discoveryType.GetMethod('KeepPreviousLevels',$static)
    $prior = [Array]::CreateInstance($deviceType,1)
    $prior[0] = [Activator]::CreateInstance($deviceType,@('p','Probe','Classic','Paired',$false,$true,$sharedId,80))
    $currentReading = [Array]::CreateInstance($deviceType,1)
    $currentReading[0] = [Activator]::CreateInstance($deviceType,@('p','Probe','Classic','Paired',$false,$true,$sharedId,$null))
    Assert-Check ($carry.Invoke($null,@($currentReading,$prior,$false))[0].BatteryPercent -eq 80) 'A disconnected endpoint retains its last known level after enrichment'
    $duplicatePrior = [Array]::CreateInstance($deviceType,2)
    $duplicatePrior[0] = $duplicatePrior[1] = $prior[0]
    Assert-Check ($carry.Invoke($null,@($currentReading,$duplicatePrior,$true))[0].BatteryPercent -eq 80) 'Duplicate Bluetooth endpoints preserve the previous charge and allow discovery to continue'
    $unknownSource.SetValue($currentReading[0],85)
    $retained = $carry.Invoke($null,@($currentReading,$prior,$false))[0]
    Assert-Check ($retained.BatteryPercent -eq 80 -and $unknownSource.GetValue($retained) -eq 85) 'An unattributed device reading preserves the last known transport reading'
    $currentReading[0].IsConnected = $true
    Assert-Check ($null -eq $carry.Invoke($null,@($currentReading,$prior,$true))[0].BatteryPercent) 'Reconnecting does not promote a cached battery level to current'
    $prior[0].IsConnected = $true
    Assert-Check ($null -eq $carry.Invoke($null,@($currentReading,$prior,$false))[0].BatteryPercent) 'A missing current report clears the connected battery tag after enrichment'
    $discovery = [Activator]::CreateInstance($discoveryType,$true)
    try {
        $discoveryType.GetField('_nextRadioCheck',$flags).SetValue($discovery,[DateTimeOffset]::MaxValue)
        $knownGroup = $discoveryType.GetField('_known',$flags).GetValue($discovery)
        $nearbyGroup = $discoveryType.GetField('_nearby',$flags).GetValue($discovery)
        $rowsField = $knownGroup.GetType().GetField('Rows',$flags)
        $rowsField.GetValue($knownGroup)[0] = $paired
        $stillNearby = [Array]::CreateInstance($deviceType,2)
        $stillNearby[0] = [Activator]::CreateInstance($deviceType,@('PAIRED','Headset','Classic','Detected',$false,$false,$sharedId,$null))
        $stillNearby[1] = [Activator]::CreateInstance($deviceType,@('other','Headset','Classic','Detected',$false,$false,[Guid]::Empty,$null))
        $rowsField.GetValue($nearbyGroup)[0] = $stillNearby
        $knownGroup.GetType().GetField('NextScan',$flags).SetValue($knownGroup,[DateTimeOffset]::MaxValue)
        $radioField = $discoveryType.GetField('_radioState',$flags)
        $radioField.SetValue($discovery,[Enum]::Parse([Nullable]::GetUnderlyingType($radioField.FieldType),'On'))
        $result = $discoveryType.GetMethod('GetStatus',$flags).Invoke($discovery,@([Action]{},$false))
        Assert-Check ($result.NewDevices.Count -eq 1 -and $result.NewDevices[0].Id -ceq 'other') 'A newly paired endpoint leaves nearby results while a same-name device remains'
        $nearbyRun = $nearbyGroup.GetType().GetField('Run',$flags)
        Assert-Check ($null -eq $nearbyRun.GetValue($nearbyGroup)) 'Subscribing to Bluetooth updates leaves nearby discovery idle'
        $gate = $discoveryType.GetField('_gate',$flags).GetValue($discovery)
        [Threading.Monitor]::Enter($gate)
        try {
            $scanNearby = $discoveryType.GetMethod('ScanNearby',$flags)
            Assert-Check ($scanNearby.Invoke($discovery,@()) -and $nearbyRun.GetValue($nearbyGroup) -and
                !$scanNearby.Invoke($discovery,@())) 'An explicit Bluetooth request starts one nearby scan'
            $discoveryType.GetMethod('ClearNearby',$flags).Invoke($discovery,@())
            $result = $discoveryType.GetMethod('GetStatus',$flags).Invoke($discovery,@($null,$false))
            Assert-Check ($null -eq $nearbyRun.GetValue($nearbyGroup) -and $result.NewDevices.Count -eq 0) 'Clearing nearby Bluetooth results stops the active scan'
        } finally { [Threading.Monitor]::Exit($gate) }
    } finally { $discovery.Dispose() }

    $classifyTray = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayIconActions').GetMethod('ClassifyButton', $static)
    Assert-Check ($classifyTray.Invoke($null, @($true,$false,'','ToolbarWindow32',$false)) -eq 'Icon') 'Classic toolbar exposes buttons without modern automation IDs'
    Assert-Check ($classifyTray.Invoke($null, @($true,$false,'','Button',$false)) -eq 'Chevron') 'Classic toolbar exposes its overflow button'
    Assert-Check ($classifyTray.Invoke($null, @($false,$false,'NotifyItemIcon','SystemTray.NormalButton',$false)) -eq 'Icon') 'Modern tray identifies application icons'
    Assert-Check ($classifyTray.Invoke($null, @($false,$false,'SystemTrayIcon','SystemTray.NormalButton',$false)) -eq 'Other') 'Input language button cannot be mistaken for tray overflow'
    Assert-Check ($classifyTray.Invoke($null, @($false,$false,'SystemTrayIcon','SystemTray.NormalButton',$true)) -eq 'Chevron') 'Modern shell locates overflow by live icon coordinates'

    $trayType = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayButton')
    $matchTray = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayIconActions').GetMethod('MatchAccessibleButton', $static)
    function New-TrayButton([string] $Label, [string] $RuntimeId, [bool] $Overflow, [bool] $Unique) {
        [Activator]::CreateInstance($trayType, @($Label,[Drawing.Point]::Empty,$Overflow,$false,[IntPtr]::Zero,16,$RuntimeId,$Unique))
    }
    $siblings = [Array]::CreateInstance($trayType, 2)
    $siblings[0] = New-TrayButton 'Same tooltip' 'A' $false $false
    $siblings[1] = New-TrayButton 'Same tooltip' 'B' $false $false
    $old = New-TrayButton 'Previous tooltip' 'B' $false $false
    Assert-Check ($matchTray.Invoke($null, @($old,$siblings)).RuntimeId -eq 'B') 'Runtime ID survives changing and duplicate tray tooltips'
    $single = [Array]::CreateInstance($trayType, 1)
    $single[0] = $siblings[0]
    Assert-Check ($null -eq $matchTray.Invoke($null, @($siblings[1],$single))) 'A closed visible icon cannot invoke its same-name sibling'
    $old = New-TrayButton 'Same tooltip' 'Old id' $true $true
    Assert-Check ($matchTray.Invoke($null, @($old,$single)).RuntimeId -eq 'A') 'Recreated overflow can resolve a unique tooltip'
    $old = New-TrayButton 'Same tooltip' 'Old id' $true $false
    Assert-Check ($null -eq $matchTray.Invoke($null, @($old,$single))) 'An originally ambiguous overflow tooltip cannot invoke the survivor'

    $placementType = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayPlacementId')
    $registered = $placementType.GetMethod('Registered', $static)
    $guid = [Guid]::NewGuid()
    $guidId = $registered.Invoke($null, @($guid,'A.exe',[uint32]1))
    Assert-Check ($guidId -ceq $registered.Invoke($null, @($guid,'B.exe',[uint32]2))) 'A registered icon GUID survives executable and uID changes'
    $appId = $registered.Invoke($null, @([Guid]::Empty,'C:\Apps\App.exe',[uint32]4))
    Assert-Check ($appId -ceq $registered.Invoke($null, @([Guid]::Empty,'c:/apps/app.exe',[uint32]4)) -and
        $appId -cne $registered.Invoke($null, @([Guid]::Empty,'C:\Apps\App.exe',[uint32]5)) -and
        $appId -cne $registered.Invoke($null, @([Guid]::Empty,'D:\Other\App.exe',[uint32]4))) 'Executable identity ignores case and keeps different apps and slots distinct'
    $p1 = 'C:\Program Files\WindowsApps\Demo.App_1.2.0.0_x64__abcdefghijklm\bin\Demo.exe'
    $p2 = 'D:\WindowsApps\Demo.App_2.0.0.0_arm64__abcdefghijklm\bin\Demo.exe'
    Assert-Check ($registered.Invoke($null, @([Guid]::Empty,$p1,[uint32]7)) -ceq
        $registered.Invoke($null, @([Guid]::Empty,$p2,[uint32]7))) 'Packaged tray identity survives an update and architecture change'

    $trayPageType = $assembly.GetType('JPSoftworks.SystemCenterExtension.NotificationAreaPage')
    $entryType = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayIconEntry')
    $identity = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.TrayIconIdentity'))
    $listType = [Collections.Generic.List`1].MakeGenericType($entryType)
    function New-AccessibleEntries($buttons) {
        $items = [Activator]::CreateInstance($listType)
        foreach ($button in $buttons) {
            $item = [Activator]::CreateInstance($entryType,@($button.RuntimeId,$button.Name,$null,$identity,$button))
            $items.Add($item)
        }
        return ,$items
    }
    $assign = $trayPageType.GetMethod('AssignAccessiblePlacementIds', $static)
    $placement = $entryType.GetProperty('PlacementId',$flags)
    $original = New-AccessibleEntries @((New-TrayButton 'Sync app' 'A' $false $true))
    $null = $assign.Invoke($null, @($original,[Activator]::CreateInstance($listType)))
    $changed = New-AccessibleEntries @((New-TrayButton 'Sync app downloading' 'A' $false $true),(New-TrayButton 'Sync app' 'B' $false $true))
    $null = $assign.Invoke($null,@($changed,$original))
    Assert-Check ($placement.GetValue($original[0]) -like 'name.*' -and $placement.GetValue($changed[0]) -ceq $placement.GetValue($original[0]) -and
        $placement.GetValue($changed[1]) -like 'session.*') 'Changing tooltip and a newcomer cannot steal a live icon choice'
    $duplicate = New-AccessibleEntries @((New-TrayButton 'Same' 'A' $false $false),(New-TrayButton 'Same' 'B' $false $false))
    $null = $assign.Invoke($null,@($duplicate,[Activator]::CreateInstance($listType)))
    Assert-Check ($placement.GetValue($duplicate[0]) -like 'session.*' -and $placement.GetValue($duplicate[0]) -cne
        $placement.GetValue($duplicate[1])) 'Indistinguishable accessibility names get separate session choices'

    $testKey = 'Software\SystemCenterExtension-Smoke-' + [Guid]::NewGuid().ToString('N')
    $store = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.TrayLayoutStore'),$flags,$null,@($testKey),$null)
    $storeType = $store.GetType()
    $testPage = $null
    $coldPage = $null
    $bulkPage = $null
    try {
        # The same accessibility element can acquire a shell registration after startup.
        $registeredEntries = [Activator]::CreateInstance($listType)
        $registeredEntry = [Activator]::CreateInstance($entryType,@('456','Sync app',$null,$identity,$null))
        $registeredEntries.Add($registeredEntry)
        $placement.SetValue($registeredEntry,$guidId)
        $entryType.GetProperty('RegisteredButton',$flags).SetValue($registeredEntry,$original[0].Button)
        $promotions = $assign.Invoke($null,@($registeredEntries,$original))
        $oldId = $placement.GetValue($original[0])
        Assert-Check ($promotions[$oldId] -ceq $guidId) 'A live accessibility icon promotes to the matching registered identity'
        $later = New-AccessibleEntries @((New-TrayButton 'Sync app' 'A' $false $true))
        $null = $assign.Invoke($null,@($later,$registeredEntries))
        Assert-Check ($placement.GetValue($later[0]) -ceq $guidId) 'A temporarily unavailable registration retains its choice on the same live element'
        $set = $storeType.GetMethod('Set',$flags)
        $read = $storeType.GetMethod('Read',$flags)
        $setDefault = $storeType.GetMethod('SetDefault',$flags)
        $defaultPlacement = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayLayout').GetProperty('DefaultOverflow',$flags)
        Assert-Check ($defaultPlacement.GetValue($read.Invoke($store,@()))) 'Unconfigured tray icons default to overflow on a fresh layout'
        $setDefault.Invoke($store,@($false,$false))
        Assert-Check (!$defaultPlacement.GetValue($read.Invoke($store,@()))) 'An explicit legacy on-dock default is preserved'
        $set.Invoke($store,@($oldId,'Sync app',$true))
        $testPage = [Activator]::CreateInstance($trayPageType,$flags,$null,@($store),$null)
        $trayPageType.GetField('_entries',$flags).SetValue($testPage,$later)
        $fallbackId = 'com.jpsoftworks.cmdpal.systemcenter.tray.' + $guidId
        $fallbackRow = $trayPageType.GetMethod('CreateItem',$flags).Invoke($testPage,@($later[0],$false,$null))
        $pin = $trayPageType.GetMethod('Restore',$flags).Invoke($testPage,@($fallbackId))
        Assert-Check ($fallbackRow.Command.Id -ceq $fallbackId -and $pin.Command.Id -ceq $fallbackId) 'A registered pin still resolves while its live button uses the accessibility fallback'
        $apply = $trayPageType.GetMethod('ApplyPromotions',$flags)
        $choices = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayLayout').GetProperty('Choices',$flags)
        $apply.Invoke($testPage,@($promotions,$read.Invoke($store,@())))
        $saved = $choices.GetValue($read.Invoke($store,@()))
        Assert-Check ($saved[$guidId].InOverflow -and !$saved.ContainsKey($oldId)) 'A name-based layout choice migrates to the registered icon'
        $set.Invoke($store,@($oldId,'Sync app',$false))
        $apply.Invoke($testPage,@($promotions,$read.Invoke($store,@())))
        $saved = $choices.GetValue($read.Invoke($store,@()))
        Assert-Check ($saved[$guidId].InOverflow -and !$saved.ContainsKey($oldId)) 'An existing registered choice takes precedence during migration'
        $testPage.Dispose()
        $storeType.GetMethod('Set',$flags).Invoke($store,@($guidId,'Offline test app',$true))
        $testPage = [Activator]::CreateInstance($trayPageType,$flags,$null,@($store),$null)
        $wait = [Diagnostics.Stopwatch]::StartNew()
        do {
            $dock = $testPage.GetItems()
            if ($dock[0].Title -eq 'Tray overflow') { break }
            Start-Sleep -Milliseconds 50
        } while ($wait.Elapsed.TotalSeconds -lt 12)
        Assert-Check ($dock[0].Command.Id -eq 'com.jpsoftworks.cmdpal.systemcenter.page.tray.overflow') 'The dock starts with an addressable overflow page'
        $overflowPage = $dock[0].Command
        $overflowRows = $overflowPage.GetItems()
        Assert-Check ($dock[0].Subtitle -eq '0 hidden icons' -and $overflowRows[0].Title -eq 'Tray icons' -and !$overflowRows[0].Command -and
            $overflowRows[1].Title -eq 'No running icons in overflow' -and $overflowRows[1].Section -eq 'Tray icons' -and
            $overflowRows[2].Title -eq 'Actions' -and !$overflowRows[2].Command) 'Empty tray overflow separates its status from commands'
        $managePage = ($overflowRows | Where-Object Title -eq 'Manage tray icons').Command
        $managementRows = $managePage.GetItems()
        Assert-Check ($managementRows[-5].Title -eq 'Actions' -and !$managementRows[-5].Command -and
            ($managementRows[-4..-2].Title -join '|') -ceq 'Default placement|Show all on dock|Hide all in overflow' -and
            @($managementRows[-4..-1] | Where-Object Section -ne 'Actions').Count -eq 0) 'Tray management groups bulk placement commands under Actions'
        $offline = $managePage.GetItems() | Where-Object Title -eq 'Offline test app'
        Assert-Check ($offline.Section -eq 'Saved choices for unavailable icons' -and !$overflowPage.GetItems().Title.Contains('Offline test app')) 'Manage saved choices while the app is unavailable'
        $null = ($offline.MoreCommands | Where-Object Title -eq 'Use default placement').Command.Invoke()
        Assert-Check ('Offline test app' -notin $managePage.GetItems().Title) 'Reset removes a saved offline rule'
        $active = $dock | Where-Object { $_.Command.Id -like 'com.jpsoftworks.cmdpal.systemcenter.tray.*' } | Select-Object -First 1
        if ($active) {
            $id = $active.Command.Id
            $placed = $managementRows | Where-Object { $_.Title -eq $active.Title -and $_.Section -eq 'On dock' }
            Assert-Check ($placed -and ($managementRows | Where-Object { !$_.Command -and $_.Title -eq 'On dock' })) 'On-dock placement rows have their own heading'
            $null = ($active.MoreCommands | Where-Object Title -eq 'Move to tray overflow').Command.Invoke()
            $overflowRows = $overflowPage.GetItems()
            $hidden = $overflowRows | Where-Object { $_.Title -eq $active.Title -and $_.Section -eq 'Tray icons' }
            $managementRows = $managePage.GetItems()
            $placed = $managementRows | Where-Object { $_.Title -eq $active.Title -and $_.Section -eq 'In tray overflow' }
            Assert-Check ($testPage.GetItems()[0].Subtitle -eq '1 hidden icon' -and $placed -and
                ($managementRows | Where-Object { !$_.Command -and $_.Title -eq 'In tray overflow' })) 'Moving an icon updates its placement group and counts only the icon'
            Assert-Check ($overflowRows[0].Title -eq 'Tray icons' -and !$overflowRows[1].Command.Id -and
                $hidden.Section -eq 'Tray icons' -and $overflowRows[2].Title -eq 'Actions' -and !$overflowRows[2].Command -and
                $overflowRows[3].Title -eq 'Manage tray icons' -and $overflowRows[3].Section -eq 'Actions' -and
                $overflowRows[4].Section -eq 'Actions') 'A moved tray icon uses tray placement without a generic dock pin'
            Assert-Check ($id -notin $testPage.GetItems().Command.Id -and $hidden -and 'Open tray icon menu' -in $hidden.MoreCommands.Title) 'Moving a running icon to overflow preserves its native actions'
            $coldPage = [Activator]::CreateInstance($trayPageType,$flags,$null,@($store),$null)
            $restored = $trayPageType.GetMethod('Restore',$flags).Invoke($coldPage,@($id))
            Assert-Check ('Show on dock' -in $restored.MoreCommands.Title) 'A cold restored command uses its persisted placement before the dock loads'
            $catalog = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayIconCatalog').GetMethod('Read',$static).Invoke($null,@())
            $registration = $catalog | Where-Object { $id -ceq ('com.jpsoftworks.cmdpal.systemcenter.tray.' + $placement.GetValue($_)) } | Select-Object -First 1
            $legacyId = 'com.jpsoftworks.cmdpal.systemcenter.tray.' + $registration.Key
            $legacy = $trayPageType.GetMethod('Restore',$flags).Invoke($coldPage,@($legacyId))
            Assert-Check ($registration -and $legacy.Command.Id -ceq $legacyId) 'Previously pinned numeric tray IDs still resolve'
            $null = ($managePage.GetItems() | Where-Object Title -eq 'Default placement').Command.Invoke()
            $null = ($hidden.MoreCommands | Where-Object Title -eq 'Show on dock').Command.Invoke()
            Assert-Check ($id -in $testPage.GetItems().Command.Id -and $id -notin $overflowPage.GetItems().Command.Id) 'An explicitly shown icon overrides the overflow default'
        }

        $testPage.Dispose()
        $set.Invoke($store,@($guidId,'Sync app',$true))
        $set.Invoke($store,@($appId,'Offline bulk test',$true))
        $fixture = [Activator]::CreateInstance($listType)
        $fixture.Add($registeredEntry)
        $fixture.Add($duplicate[0])
        $sessionId = $placement.GetValue($duplicate[0])
        $bulkPage = [Activator]::CreateInstance($trayPageType,$flags,$null,@($store),$null)
        $trayPageType.GetField('_entries',$flags).SetValue($bulkPage,$fixture)
        $trayPageType.GetField('_layout',$flags).SetValue($bulkPage,$read.Invoke($store,@()))
        $trayPageType.GetField('_initialized',$flags).SetValue($bulkPage,$true)
        $idleTimer = [Threading.Timer]::new([Threading.TimerCallback]{},$null,-1,-1)
        $trayPageType.GetField('_timer',$flags).SetValue($bulkPage,$idleTimer)
        $temporaryChoices = $trayPageType.GetField('_sessionChoices',$flags).GetValue($bulkPage)
        $temporaryChoices[$sessionId] = $true
        $null = $trayPageType.GetMethod('RebuildItems',$flags).Invoke($bulkPage,@($false))
        $bulkManage = $trayPageType.GetProperty('Manage',$flags).GetValue($bulkPage)
        $null = ($bulkManage.GetItems() | Where-Object Title -ceq 'Show all on dock').Command.Invoke()
        $layout = $read.Invoke($store,@())
        Assert-Check (!$defaultPlacement.GetValue($layout) -and $choices.GetValue($layout).Count -eq 0 -and
            $temporaryChoices.Count -eq 0 -and $bulkPage.GetItems().Count -eq 3) 'Show all brings registered and session icons onto the dock and clears saved placements'

        $null = ($bulkManage.GetItems() | Where-Object Title -ceq 'Sync app').Command.Invoke()
        $layout = $read.Invoke($store,@())
        Assert-Check ($choices.GetValue($layout)[$guidId].InOverflow) 'Individual choices still persist after a bulk placement change'
        $null = ($bulkManage.GetItems() | Where-Object Title -ceq 'Default placement').Command.Invoke()
        $layout = $read.Invoke($store,@())
        Assert-Check ($defaultPlacement.GetValue($layout) -and $choices.GetValue($layout)[$guidId].InOverflow) 'Changing only the default preserves individual choices'
        $null = ($bulkManage.GetItems() | Where-Object Title -ceq 'Sync app').Command.Invoke()
        $null = ($bulkManage.GetItems() | Where-Object Title -ceq 'Same').Command.Invoke()
        Assert-Check ($bulkPage.GetItems().Count -eq 3) 'Individual registered and session choices can show icons with overflow as the default'
        $null = ($bulkManage.GetItems() | Where-Object Title -ceq 'Hide all in overflow').Command.Invoke()
        $layout = $read.Invoke($store,@())
        Assert-Check ($defaultPlacement.GetValue($layout) -and $choices.GetValue($layout).Count -eq 0 -and
            $temporaryChoices.Count -eq 0 -and $bulkPage.GetItems().Count -eq 1 -and $bulkPage.GetItems()[0].Subtitle -ceq '2 hidden icons') 'Hide all returns registered and session icons to overflow and clears saved placements'
    } finally {
        if ($bulkPage) { $bulkPage.Dispose() }
        if ($coldPage) { $coldPage.Dispose() }
        if ($testPage) { $testPage.Dispose() }
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($testKey,$false)
    }

    $cacheProbe = [IO.Directory]::CreateTempSubdirectory('SystemCenter-TrayCache-')
    $ownedFiles = @()
    try {
        $now = [DateTime]::UtcNow
        $live = [Collections.Generic.HashSet[string]]::new()
        $ownedFiles = @(0..259 | ForEach-Object { Join-Path $cacheProbe.FullName ($_.ToString('X64') + '.png') })
        for ($i=0; $i -lt $ownedFiles.Count; $i++) {
            [IO.File]::WriteAllBytes($ownedFiles[$i], [byte[]]@(1))
            [IO.File]::SetLastWriteTimeUtc($ownedFiles[$i], $(if ($i -lt 2) { $now.AddDays(-8) } else { $now.AddSeconds(-$i) }))
        }
        $null = $live.Add([IO.Path]::GetFileName($ownedFiles[0]))
        $sweep = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayIconArtwork').GetMethod('Sweep', $static)
        $null = $sweep.Invoke($null, @($cacheProbe,$live,$now))
        Assert-Check ([IO.File]::Exists($ownedFiles[0]) -and ![IO.File]::Exists($ownedFiles[1])) 'Tray cache retains live artwork while expiring old images'
        Assert-Check ($cacheProbe.GetFiles().Count -eq 256) 'Tray cache bounds changing artwork during long sessions'
        $publish = $assembly.GetType('JPSoftworks.SystemCenterExtension.TrayIconArtwork').GetMethod('Publish', $static)
        $argsForPublish = @($cacheProbe.FullName,[byte[]]@(1,2,3),$false)
        $file = $publish.Invoke($null, $argsForPublish)
        $ownedFiles += $file
        [IO.File]::Delete($file)
        $null = $publish.Invoke($null, $argsForPublish)
        Assert-Check ($argsForPublish[2] -and [IO.File]::Exists($file)) 'Missing active tray artwork is recreated for host refresh'
    } finally {
        foreach ($owned in $ownedFiles) { [IO.File]::Delete($owned) }
        $cacheProbe.Delete()
    }

    $audioBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.audio')
    $windowsAudioActions = @($audioBand.Command.GetItems()[0].MoreCommands | Select-Object -First 3 |
        Where-Object { $_.Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] })
    Assert-Check (($windowsAudioActions.Title -join '|') -ceq 'Sound settings|Open Windows volume mixer|Troubleshoot sound problems') 'Audio dock puts Windows sound actions before volume controls'
    $dockActions = $audioBand.Command.GetItems()[0].MoreCommands.Title
    $missingPresets = @(0, 25, 50, 75, 100 | Where-Object { "Set volume to $_%" -notin $dockActions })
    Assert-Check (!$missingPresets.Count -and 'Mute or unmute master output' -in $dockActions) 'Audio dock offers mute and all five volume presets'
    $presetGlyphs = (0xE992, 0xE993, 0xE994, 0xE995, 0xE995 | ForEach-Object { [char]$_ }) -join '|'
    $dockPresets = @($audioBand.Command.GetItems()[0].MoreCommands | Where-Object Title -clike 'Set volume to *')
    Assert-Check (($dockPresets.Icon.Dark.Icon -join '|') -ceq $presetGlyphs -and
        ($dockPresets.Command.Icon.Dark.Icon -join '|') -ceq $presetGlyphs) 'Volume presets use the glyph for their target level'
    $audioRows = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.audio').Command.GetItems()
    Assert-Check ('Play or pause' -notin $audioRows.Title -and 'Next track' -notin $audioRows.Title -and 'Previous track' -notin $audioRows.Title) 'Audio page excludes playback transport commands'
    $audioMenu = $audioBand.Command.GetItems()[0].MoreCommands | Where-Object { $_.RequestedShortcut.Vkey }
    Assert-Check (@($audioMenu).Count -eq 9 -and @($audioMenu.RequestedShortcut.Vkey | Sort-Object -Unique).Count -eq 9) 'Nine distinct audio shortcuts on the dock'
    $volumePage = ($audioMenu | Where-Object { $_.Command.Name -eq 'Set exact volume' }).Command
    Assert-Check ([object]::ReferenceEquals($volumePage,($homeCommands | Where-Object Title -ceq 'Set volume...').Command)) 'Home and the dock share the exact volume form'
    $mixer = ($homeCommands | Where-Object Title -ceq 'Open volume mixer').Command
    Assert-Check ([object]::ReferenceEquals($mixer,($audioRows | Where-Object Title -ceq 'Open volume mixer').Command)) 'Home and the audio page open the same mixer'
    $deadline = [datetime]::UtcNow.AddSeconds(8)
    do {
        $mixerRows = $mixer.GetItems()
        if ('Reading playback sessions...' -cnotin $mixerRows.Title) { break }
        Start-Sleep -Milliseconds 100
    } while ([datetime]::UtcNow -lt $deadline)
    Assert-Check ('Reading playback sessions...' -cnotin $mixerRows.Title -and $mixerRows[-2].Title -ceq 'Open Windows volume mixer' -and
        $mixerRows[-1].Title -ceq 'Reset app volumes' -and $mixerRows[-1].Command.PSObject.Methods['Invoke']) 'Mixer loads live sessions and ends with Windows Settings and reset'
    $legacyMixer = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.volume.mixer')
    Assert-Check ($legacyMixer.Title -ceq $mixerRows[-2].Title -and $legacyMixer.Command.PSObject.Methods['Invoke']) 'Restore the original Windows mixer shortcut'
    $sessionType = $assembly.GetType('JPSoftworks.SystemCenterExtension.MixerSession')
    $sessions = [Array]::CreateInstance($sessionType,3)
    $appPath = [Environment]::ProcessPath
    $sessions[0] = [Activator]::CreateInstance($sessionType,@('fixture-speakers','Speakers',"exe:$appPath",'Test player','s1',30,$false))
    $sessions[1] = [Activator]::CreateInstance($sessionType,@('fixture-speakers','Speakers',"exe:$appPath",'Test player','s2',70,$true))
    $sessions[2] = [Activator]::CreateInstance($sessionType,@('fixture-headphones','Headphones',"exe:$appPath",'Test player','h1',57,$true))
    $snapshot = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.MixerSnapshot'),@($sessions,$true,80,$false,'Speakers'))
    $iconReader = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.MixerAppIcons'))
    $snapshot = $iconReader.GetType().GetMethod('Apply',$flags).Invoke($iconReader,@($snapshot))
    $buildMixerItems = $mixer.GetType().GetMethod('BuildItems',$flags)
    $fixtureRows = $buildMixerItems.Invoke($mixer,@($snapshot)).Items
    $firstApp = $fixtureRows | Where-Object { $_.GetType().Name -ne 'Separator' -and $_.Section -ceq 'Apps' } | Select-Object -First 1
    Assert-Check ($firstApp.Title -ceq 'System sounds') 'Mixer puts the System sounds status first in Apps when Windows has no matching session'
    $appRows = @($fixtureRows | Where-Object Title -ceq 'Test player')
    $headphones, $speakers = $appRows
    Assert-Check ($appRows.Count -eq 2 -and $speakers.Subtitle -ceq '30-70% - Partly muted - Speakers' -and $speakers.Tags.Count -eq 0 -and
        $headphones.Subtitle -ceq '57% - Muted - Headphones' -and $headphones.Tags.Count -eq 1 -and
        $headphones.Tags[0].Text -cmatch '^(?:\u25FC\uFE0E){6}(?:\u25FB\uFE0E){4}$') 'Mixer shows a range for mixed levels and a meter tag for a shared level'
    Assert-Check ($mixer.Icon.Dark.Icon -ceq [string][char]0xF4C3 -and $speakers.Icon.Dark.Icon -ceq $appPath -and
        $headphones.Icon.Dark.Icon -ceq $appPath) 'Mixer uses the mix volume glyph and shows the app icon in both mute states'
    $masterRow = $fixtureRows[1]
    Assert-Check ($fixtureRows[0].GetType().Name -ceq 'Separator' -and $fixtureRows[0].Title -ceq 'Volume' -and
        $masterRow.Title -ceq 'Master volume' -and $masterRow.Section -ceq 'Volume') 'Master volume leads the mixer in its own Volume section'
    Assert-Check ($fixtureRows[-3].GetType().Name -ceq 'Separator' -and $fixtureRows[-3].Title -ceq 'Mixer controls' -and
        $fixtureRows[-2].Title -ceq 'Open Windows volume mixer' -and $fixtureRows[-1].Title -ceq 'Reset app volumes' -and
        $fixtureRows[-1].Subtitle -ceq 'Set playback sessions on all outputs to 100%' -and
        $fixtureRows[-1].Section -ceq 'Mixer controls') 'Mixer controls follow the apps and end with reset'
    Assert-Check ($masterRow.Command.Name -ceq 'Mute' -and $speakers.Command.Name -ceq 'Mute' -and $headphones.Command.Name -ceq 'Unmute' -and
        [object]::ReferenceEquals($masterRow.MoreCommands[0].Command,$volumePage)) 'Mixer primary action toggles mute and exact volume comes first on master'
    foreach ($row in $masterRow,$speakers,$headphones) {
        $menu = @($row.MoreCommands | ForEach-Object { if ($_.GetType().Name -ceq 'Separator') { '---' } else { $_.Title } })
        Assert-Check (($menu -join '|') -ceq 'Set exact volume|---|Volume up|Volume down|---|Set volume to 0%|Set volume to 25%|Set volume to 50%|Set volume to 75%|Set volume to 100%') "Mixer secondary command groups for $($row.Title) on $($row.Section)"
    }
    $volumeRows = @($audioBand.Command.GetItems()[0], ($fixtureRows | Where-Object Title -ceq 'Master volume'), $speakers)
    $volumeRows += @($audioRows | Where-Object { $_.Title -ceq 'Master volume' -and $_.MoreCommands })
    foreach ($row in $volumeRows) {
        $up = ($row.MoreCommands | Where-Object Title -ceq 'Volume up').RequestedShortcut
        $down = ($row.MoreCommands | Where-Object Title -ceq 'Volume down').RequestedShortcut
        Assert-Check ($up.Vkey -eq [int][ConsoleKey]::Add -and $down.Vkey -eq [int][ConsoleKey]::Subtract -and
            $up.Modifiers -ceq 'Control' -and $down.Modifiers -ceq 'Control') "Numeric keypad volume shortcuts on $($row.Title)"
    }
    $mixedForm = $speakers.MoreCommands[0].Command.GetContent()[0]
    Assert-Check ($null -eq ($mixedForm.TemplateJson | ConvertFrom-Json).body[0].value -and
        ($headphones.MoreCommands[0].Command.GetContent()[0].TemplateJson | ConvertFrom-Json).body[0].value -eq 57) 'Mixer exact level starts blank for mixed volumes and shows a shared level'
    Assert-Check ($speakers.Command.Invoke().Args.Message -like '*unavailable*' -and
        ($speakers.MoreCommands | Where-Object Title -ceq 'Set volume to 25%').Command.Invoke().Args.Message -like '*unavailable*') 'Mixer primary mute and preset both revalidate the selected app'
    Assert-Check ($mixedForm.SubmitForm('{"level":-1}').Args.Message -like 'Enter a whole number*' -and
        $mixedForm.SubmitForm('{"level":55}').Args.Message -like '*unavailable*') 'Mixer rejects invalid levels and a playback device that disappeared'

    $routingSessions = [Array]::CreateInstance($sessionType, 3)
    $routingSessions[0] = [Activator]::CreateInstance($sessionType, @('a','Earlier device',"exe:$appPath",'Earlier app','a',50,$false))
    $routingSessions[1] = [Activator]::CreateInstance($sessionType, @('z','Later device','system','System sounds','z',40,$false))
    $routingSessions[2] = [Activator]::CreateInstance($sessionType, @('z','Later device','session:anonymous','Audio app','unknown',60,$false))
    $processId = $sessionType.GetProperty('ProcessId', $flags)
    $processId.SetValue($routingSessions[0], [uint32]$PID)
    $processId.SetValue($routingSessions[2], [uint32]$PID)
    $sessionType.GetProperty('OutputIsHeadphones', $flags).SetValue($routingSessions[1], $true)
    $routingSnapshot = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.MixerSnapshot'), @($routingSessions,$true,80,$false,'Earlier device'))
    $routingView = $buildMixerItems.Invoke($mixer, @($routingSnapshot))
    $routingRows = $routingView.Items
    $mixerSections = $routingRows | Where-Object { $_.GetType().Name -eq 'Separator' }
    $orderedApps = $routingRows | Where-Object { $_.GetType().Name -ne 'Separator' -and $_.Section -ceq 'Apps' }
    Assert-Check (($mixerSections.Title -join '|') -ceq 'Volume|Apps|Mixer controls' -and
        ($orderedApps.Title -join '|') -ceq 'System sounds|Audio app|Earlier app') 'System sounds lead the single alphabetical app list'
    $routeApp = $routingRows | Where-Object Title -ceq 'Earlier app'
    $routeRow = $routingView.Apps | Where-Object { [object]::ReferenceEquals($_.GetType().GetProperty('Item',$flags).GetValue($_),$routeApp) }
    $updateRouteRow = $routeRow.GetType().GetMethod('Update',$flags)
    $changingSessions = [Array]::CreateInstance($sessionType,2)
    $changingSessions[0] = [Activator]::CreateInstance($sessionType, @('a','Earlier device',"exe:$appPath",'Earlier app','first',50,$false))
    $changingSessions[1] = [Activator]::CreateInstance($sessionType, @('a','Earlier device',"exe:$appPath",'Earlier app','second',50,$false))
    $updateRouteRow.Invoke($routeRow,@($mixer,$changingSessions))
    Assert-Check ('Set output device...' -cnotin $routeApp.MoreCommands.Title -and 'Set input device...' -cnotin $routeApp.MoreCommands.Title) 'A reused mixer row removes routing when its sessions lose their routable process'
    $processId.SetValue($changingSessions[1], [uint32]$PID)
    $updateRouteRow.Invoke($routeRow,@($mixer,$changingSessions))
    $routePicker = ($routeApp.MoreCommands | Where-Object Title -ceq 'Set output device...').Command
    Assert-Check ($routePicker.Id -clike "*.route.output.$PID") 'A later routable session restores the mixer picker with its own process ID'
    $updateRouteRow.Invoke($routeRow,@($mixer,$changingSessions))
    Assert-Check ([object]::ReferenceEquals($routePicker,($routeApp.MoreCommands | Where-Object Title -ceq 'Set output device...').Command)) 'A volume refresh preserves the existing mixer routing picker'
    $restoreSessions = [Array]::CreateInstance($sessionType,1)
    $restoreSessions[0] = $routingSessions[0]
    $updateRouteRow.Invoke($routeRow,@($mixer,$restoreSessions))
    $systemRow = $routingRows | Where-Object Title -ceq 'System sounds'
    $anonymous = $routingRows | Where-Object Title -ceq 'Audio app'
    Assert-Check ($systemRow.Subtitle.EndsWith('Later device') -and
        $systemRow.Icon.Dark.Icon.EndsWith('Audio-Headphones-Dark.svg') -and
        $systemRow.Icon.Light.Icon.EndsWith('Audio-Headphones-Light.svg')) 'System sounds show their playback device and its themed icon'
    Assert-Check ('Set output device...' -cin $routeApp.MoreCommands.Title -and 'Set input device...' -cin $routeApp.MoreCommands.Title -and
        !($systemRow.MoreCommands.Title -like 'Set * device...') -and !($anonymous.MoreCommands.Title -like 'Set * device...')) 'Only identified mixer apps expose input and output routing'
    $audioDeviceType = $assembly.GetType('JPSoftworks.SystemCenterExtension.AudioDeviceSnapshot')
    $routeDevices = [Array]::CreateInstance($audioDeviceType, 2)
    $routeDevices[0] = [Activator]::CreateInstance($audioDeviceType, @('default-output','Speakers',$true,$true))
    $routeDevices[1] = [Activator]::CreateInstance($audioDeviceType, @('other-output','Headphones',$false,$false))
    $routeLabel = $assembly.GetType('JPSoftworks.SystemCenterExtension.AudioDeviceManager').GetMethod('DescribeMixerRoute', $static)
    $defaults = [string[]]@('default-output','default-output','default-output')
    Assert-Check ($null -eq $routeLabel.Invoke($null, @([string[]]@($null,'DEFAULT-OUTPUT',$null),$defaults,$routeDevices))) 'Mixer omits system defaults and explicit choices matching them'
    Assert-Check ($routeLabel.Invoke($null, @([string[]]@('other-output','other-output',$null),$defaults,$routeDevices)) -ceq 'Headphones') 'Mixer shows a nondefault device once across audio roles'
    Assert-Check ($routeLabel.Invoke($null, @([string[]]@('disconnected',$null,$null),$defaults,$routeDevices)) -ceq 'Saved device unavailable') 'Mixer reports an unavailable saved device'
    $sessionType.GetProperty('PreferredOutputName', $flags).SetValue($routingSessions[0], 'Headphones')
    $sessionType.GetProperty('PreferredInputName', $flags).SetValue($routingSessions[0], 'USB microphone')
    $withRouteLabels = $buildMixerItems.Invoke($mixer, @($routingSnapshot)).Items | Where-Object Title -ceq 'Earlier app'
    Assert-Check ($withRouteLabels.Subtitle -ceq '50% - Unmuted - Earlier device - Output: Headphones - Input: USB microphone' -and
        $routeApp.Subtitle -ceq '50% - Unmuted - Earlier device') 'Mixer app rows show their playback device and nondefault device preferences'

    $audioService = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.SystemCenterService'))
    $audioFixture = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.AudioPage'),@($audioService,$null))
    $audioUpdate = $audioFixture.GetType().GetMethod('UpdateVolume',$flags)
    $masterFixture = $audioFixture.GetType().GetField('_masterVolume',$flags).GetValue($audioFixture)
    $audioStatusType = $assembly.GetType('JPSoftworks.SystemCenterExtension.AudioStatusSnapshot')
    $micUnavailable = $assembly.GetType('JPSoftworks.SystemCenterExtension.MicrophoneStatus').GetField('Unavailable',$static).GetValue($null)
    $noDevices = [Array]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.AudioDeviceSnapshot'),0)
    $volumeBefore = [Activator]::CreateInstance($audioStatusType,@($true,25,$false,'Speakers',$micUnavailable,$noDevices,$noDevices))
    $volumeAfter = [Activator]::CreateInstance($audioStatusType,@($true,50,$true,'Speakers',$micUnavailable,$noDevices,$noDevices))
    $volumeUnavailable = [Activator]::CreateInstance($audioStatusType,@($false,0,$false,$null,$micUnavailable,$noDevices,$noDevices))
    $null = $audioUpdate.Invoke($audioFixture,@($volumeBefore))
    $presets = $masterFixture.MoreCommands
    $masterCommand = $masterFixture.Command
    $listChanged = [Threading.ManualResetEventSlim]::new()
    $listEvent = $audioFixture.GetType().GetEvent('ItemsChanged')
    $listParameters = foreach ($p in $listEvent.EventHandlerType.GetMethod('Invoke').GetParameters()) {
        [Linq.Expressions.Expression]::Parameter($p.ParameterType,$p.Name)
    }
    $signalListChange = [Linq.Expressions.Expression]::Call([Linq.Expressions.Expression]::Constant($listChanged),$listChanged.GetType().GetMethod('Set'))
    $onListChange = [Linq.Expressions.Expression]::Lambda($listEvent.EventHandlerType,$signalListChange,[Linq.Expressions.ParameterExpression[]]$listParameters).Compile()
    $listEvent.AddEventHandler($audioFixture,$onListChange)
    try {
        $null = $audioUpdate.Invoke($audioFixture,@($volumeAfter))
        Assert-Check (!$listChanged.IsSet -and $masterFixture.Subtitle -ceq '50% muted - Speakers' -and
            $masterFixture.Tags.Count -eq 1 -and $masterFixture.Tags[0].Text -cmatch '^(?:\u25FC\uFE0E){5}(?:\u25FB\uFE0E){5}$' -and
            [object]::ReferenceEquals($masterCommand,$masterFixture.Command) -and $masterCommand.Name -ceq 'Unmute' -and
            [object]::ReferenceEquals($presets,$masterFixture.MoreCommands) -and ($presets | Where-Object Subtitle -ceq 'Current volume').Title -ceq 'Set volume to 50%') 'Master volume meter tag and presets update without refreshing the page'
        $updatedPresets = @($masterFixture.MoreCommands | Where-Object Title -clike 'Set volume to *')
        Assert-Check (($updatedPresets.Icon.Dark.Icon -join '|') -ceq $presetGlyphs -and
            ($updatedPresets.Command.Icon.Dark.Icon -join '|') -ceq $presetGlyphs) 'Changing the current volume preserves preset glyphs'
        $null = $audioUpdate.Invoke($audioFixture,@($volumeUnavailable))
        Assert-Check $listChanged.IsSet 'Losing the master volume endpoint refreshes the page'
    } finally { $listEvent.RemoveEventHandler($audioFixture,$onListChange); $listChanged.Dispose() }

    $mixerFixture = [Activator]::CreateInstance($mixer.GetType(),$flags,$null,@($audioService,$audioFixture),$null)
    $mixerView = $buildMixerItems.Invoke($mixerFixture,@($snapshot))
    $mixer.GetType().GetField('_view',$flags).SetValue($mixerFixture,$mixerView)
    $mixerUpdate = $mixer.GetType().GetMethod('TryUpdateItems',$flags)
    $fixtureApp = $mixerView.Items | Where-Object { $_.Title -ceq 'Test player' -and $_.Subtitle -clike '* - Speakers' }
    $fixtureExact = $fixtureApp.MoreCommands[0].Command
    $changedSessions = $sessions.Clone()
    $changedSessions[0] = [Activator]::CreateInstance($sessionType,@('fixture-speakers','Speakers',"exe:$appPath",'Test player','s1',25,$true))
    $changedSessions[1] = [Activator]::CreateInstance($sessionType,@('fixture-speakers','Speakers',"exe:$appPath",'Test player','s2',25,$true))
    $changedMixer = [Activator]::CreateInstance($snapshot.GetType(),@($changedSessions,$true,50,$true,'Speakers'))
    $fixtureMaster = $mixerView.Items | Where-Object Title -ceq 'Master volume'
    Assert-Check ($mixerUpdate.Invoke($mixerFixture,@($changedMixer)) -and $fixtureApp.Subtitle -ceq '25% - Muted - Speakers' -and
        $fixtureApp.Tags.Count -eq 1 -and $fixtureApp.Tags[0].Text -cmatch '^(?:\u25FC\uFE0E){3}(?:\u25FB\uFE0E){7}$' -and
        $fixtureApp.Command.Name -ceq 'Unmute' -and [object]::ReferenceEquals($fixtureExact,$fixtureApp.MoreCommands[0].Command) -and
        ($fixtureExact.GetContent()[0].TemplateJson | ConvertFrom-Json).body[0].value -eq 25 -and
        $fixtureMaster.Subtitle -ceq '50% - Muted - Speakers' -and $fixtureMaster.Tags.Count -eq 1 -and
        $fixtureMaster.Tags[0].Text -cmatch '^(?:\u25FC\uFE0E){5}(?:\u25FB\uFE0E){5}$') 'Mixer updates master and app meter tags and the exact-volume form in place'
    Assert-Check ($mixerUpdate.Invoke($mixerFixture,@($snapshot)) -and $fixtureApp.Subtitle -ceq '30-70% - Partly muted - Speakers' -and
        $fixtureApp.Tags.Count -eq 0) 'Mixer removes the meter tag when app volume levels diverge'
    $redirectedSessions = $sessions.Clone()
    $redirectedSessions[0] = $sessionType.GetMethod('<Clone>$').Invoke($sessions[0], @())
    $sessionType.GetProperty('PreferredInputName', $flags).SetValue($redirectedSessions[0], 'USB microphone')
    $redirectedMixer = [Activator]::CreateInstance($snapshot.GetType(), @($redirectedSessions,$true,80,$false,'Speakers'))
    $sameMixer = $mixer.GetType().GetMethod('IsSame', $flags)
    Assert-Check (!$sameMixer.Invoke($mixerFixture, @($redirectedMixer,$snapshot)) -and
        $mixerUpdate.Invoke($mixerFixture, @($redirectedMixer)) -and $fixtureApp.Subtitle -like '* - Input: USB microphone' -and
        $mixerUpdate.Invoke($mixerFixture, @($snapshot)) -and $fixtureApp.Subtitle -ceq '30-70% - Partly muted - Speakers') 'Mixer route changes update and clear labels on the existing row'
    $emptyMixer = [Activator]::CreateInstance($snapshot.GetType(),@([Array]::CreateInstance($sessionType,0),$true,50,$true,'Speakers'))
    Assert-Check (!$mixerUpdate.Invoke($mixerFixture,@($emptyMixer))) 'Removing mixer apps requires a list refresh'
    $emptyMixerView = $buildMixerItems.Invoke($mixerFixture, @($emptyMixer))
    $mixer.GetType().GetField('_view', $flags).SetValue($mixerFixture, $emptyMixerView)
    Assert-Check ($emptyMixerView.Items[-1].Command.Invoke().Args.Message -like '*No app playback volumes to reset*') 'Mixer reset handles an empty app list'

    $mixerSnapshotField = $mixer.GetType().BaseType.GetField('_snapshot', $flags)
    $mixerOpenedField = $mixer.GetType().BaseType.GetField('_opened', $flags)
    $mixerOpenedField.SetValue($mixerFixture, 1)
    $mixerSnapshotField.SetValue($mixerFixture, $snapshot)
    $allOutputRows = $mixerFixture.GetItems()
    $outputFilters = $mixerFixture.Filters
    $options = $outputFilters.GetFilters()
    Assert-Check (($options.Name -join '|') -ceq 'All outputs|Headphones|Speakers' -and
        $outputFilters.CurrentFilterId -ceq $options[0].Id -and @($allOutputRows | Where-Object Title -ceq 'Test player').Count -eq 2) 'Mixer defaults to all outputs and lists each playback device once'

    $filterRefreshes = [Collections.Generic.List[int]]::new()
    $mixerFixture.add_ItemsChanged({ param($sender, $change) $filterRefreshes.Add($change.TotalItems) })
    $outputFilters.CurrentFilterId = $options[1].Id
    $headphoneRows = $mixerFixture.GetItems()
    $filteredApps = @($headphoneRows | Where-Object Title -ceq 'Test player')
    Assert-Check (($filterRefreshes -join '|') -ceq '-2' -and $filteredApps.Count -eq 1 -and $filteredApps[0].Subtitle -clike '* - Headphones' -and
        $headphoneRows[-1].Subtitle -ceq 'Set playback sessions on Headphones to 100%') 'Selecting an output refreshes the mixer and scopes the app rows and reset label'

    $filterUpdateSessions = $sessions.Clone()
    $filterUpdateSessions[2] = [Activator]::CreateInstance($sessionType,@('fixture-headphones','Headphones',"exe:$appPath",'Test player','h1',65,$true))
    $filterUpdate = [Activator]::CreateInstance($snapshot.GetType(),@($filterUpdateSessions,$true,80,$false,'Speakers'))
    $mixerSnapshotField.SetValue($mixerFixture, $filterUpdate)
    $updatedFilterRows = $mixerFixture.GetItems()
    Assert-Check ([object]::ReferenceEquals($outputFilters, $mixerFixture.Filters) -and $outputFilters.CurrentFilterId -ceq $options[1].Id -and
        [object]::ReferenceEquals($filteredApps[0], ($updatedFilterRows | Where-Object Title -ceq 'Test player')) -and
        $filteredApps[0].Subtitle -ceq '65% - Muted - Headphones') 'Mixer volume updates preserve the chosen output and update the app row in place'

    $replacementSessions = $sessions.Clone()
    $replacementSessions[2] = [Activator]::CreateInstance($sessionType,@('fixture-other','Speakers',"exe:$appPath",'Test player','other',57,$true))
    $replacedOutput = [Activator]::CreateInstance($snapshot.GetType(),@($replacementSessions,$true,80,$false,'Speakers'))
    $mixerSnapshotField.SetValue($mixerFixture, $replacedOutput)
    $replacementRows = $mixerFixture.GetItems()
    $replacementFilters = $mixerFixture.Filters.GetFilters()
    Assert-Check (($replacementFilters.Name -join '|') -ceq 'All outputs|Speakers (1)|Speakers (2)' -and
        $replacementFilters[1].Id -cne $replacementFilters[2].Id -and $mixerFixture.Filters.CurrentFilterId -ceq $replacementFilters[0].Id -and
        @($replacementRows | Where-Object Title -ceq 'Test player').Count -eq 2) 'Mixer falls back to all outputs when the selection disappears and distinguishes equal device names'

    $oneOutputSessions = [Array]::CreateInstance($sessionType, 2)
    [Array]::Copy($sessions, $oneOutputSessions, 2)
    $oneOutput = [Activator]::CreateInstance($snapshot.GetType(),@($oneOutputSessions,$true,80,$false,'Speakers'))
    $mixerSnapshotField.SetValue($mixerFixture, $oneOutput)
    $null = $mixerFixture.GetItems()
    $mixerOpenedField.SetValue($mixerFixture, 0)
    Assert-Check ($null -eq $mixerFixture.Filters) 'Mixer hides the filter when only one output has sessions'
    Assert-Check ($headphoneRows[-1].Command.Invoke().Args.Message -ceq 'No app playback volumes to reset') 'A stale mixer reset cannot affect other outputs'

    $mixerOpenedField.SetValue($mixerFixture, 1)
    $mixerSnapshotField.SetValue($mixerFixture, $snapshot)
    $null = $mixerFixture.GetItems()
    $mixerOpenedField.SetValue($mixerFixture, 0)
    Assert-Check ($headphoneRows[-1].Command.Invoke().Args.Message -ceq 'Reset 0 of 1 playback sessions to 100%' -and
        $allOutputRows[-1].Command.Invoke().Args.Message -ceq 'Reset 0 of 3 playback sessions to 100%') 'Mixer reset sends only the named output sessions and all-output reset sends all sessions'

    $mixerFixture.Dispose()

    $form = $volumePage.GetContent()[0]
    Assert-Check (($form.TemplateJson | ConvertFrom-Json).body[0].type -eq 'Input.Number') 'Exact volume provides a numeric input'
    foreach ($invalid in '{"level":-1}', '{"level":"101"}', '{"level":1.5}', '{') {
        $result = $form.SubmitForm($invalid)
        Assert-Check ($result.Args.Message -like '*whole number*') "Reject invalid volume $invalid"
    }
    $master = $audioRows | Where-Object Title -eq 'Master volume'
    if ($master.MoreCommands.Count) {
        Assert-Check ($master.Command.Name -cin 'Mute','Unmute' -and 'Mute or unmute master output' -notin $master.MoreCommands.Title) 'Master volume exposes one mute action'
    }
    $indicator = $assembly.GetType('JPSoftworks.SystemCenterExtension.SystemCenterService').GetMethod('BuildLanguageIndicator', $static)
    Assert-Check ($indicator.Invoke($null, @('00000405','Czech')) -eq 'CES') 'Czech layout uses its ISO indicator'
    $languageIcon = $assembly.GetType('JPSoftworks.SystemCenterExtension.LanguageIconFactory').GetMethod('GetIcon', $static)
    Assert-Check ($languageIcon.Invoke($null, @('CES',$true)).Dark.Icon -eq '|Initials|CES|info|square') 'Selected language uses native initials'
    $dockLanguageIcon = $assembly.GetType('JPSoftworks.SystemCenterExtension.LanguageIconFactory').GetMethod('GetDockIcon', $static)
    $prefix = '|ThemedSvg|'
    $font = [System.Drawing.FontFamily]::new('Segoe UI Semibold')
    $format = [System.Drawing.StringFormat]::GenericTypographic
    $naturalGlyphs = [System.Drawing.Drawing2D.GraphicsPath]::new()
    try {
        foreach ($code in 'EN','CES','ENG','FIL','IME','WWW','III') {
            $icon = $dockLanguageIcon.Invoke($null,@($code))
            Assert-Check ($icon.Dark.Icon.StartsWith($prefix) -and $icon.Light.Icon.StartsWith($prefix)) "Theme-aware dock indicator for $code"
            $svg = [xml]$icon.Dark.Icon.Substring($prefix.Length)
            $lightSvg = [xml]$icon.Light.Icon.Substring($prefix.Length)
            Assert-Check ($svg.svg.'fill-opacity' -ceq '0.772549' -and
                $lightSvg.svg.'fill-opacity' -ceq '0.619608') "Dock language icon uses the Fluent foreground for $code"
            $glyphs = $svg.svg.path | Where-Object { $_.'fill-rule' -eq 'evenodd' }
            $rules = $svg.svg.path | Where-Object { $_.stroke -ceq '{{ThemeColor}}' }
            $points = [regex]::Matches($glyphs.d, '[ML]([\d.]+),([\d.]+)')
            $xs = @($points | ForEach-Object { [double]::Parse($_.Groups[1].Value,[cultureinfo]::InvariantCulture) }) | Measure-Object -Minimum -Maximum
            $ys = @($points | ForEach-Object { [double]::Parse($_.Groups[2].Value,[cultureinfo]::InvariantCulture) }) | Measure-Object -Minimum -Maximum
            Assert-Check ($svg.svg.title -ceq $code -and !$svg.svg.rect -and $svg.svg.fill -ceq '{{ThemeColor}}' -and
                $rules.fill -ceq 'none' -and $rules.d -ceq 'M1 2.5H31M1 29.5H31' -and
                $points.Count -gt 8 -and $xs.Minimum -ge 1 -and $xs.Maximum -le 31 -and
                $ys.Minimum -ge 5.8 -and $ys.Maximum -le 26.2) "Both dock indicator bars span the full width of $code"

            $naturalGlyphs.Reset()
            $naturalGlyphs.AddString($code, $font, [int][System.Drawing.FontStyle]::Regular, 100, [System.Drawing.PointF]::Empty, $format)
            $bounds = $naturalGlyphs.GetBounds()
            $width = $xs.Maximum - $xs.Minimum
            $height = $ys.Maximum - $ys.Minimum
            Assert-Check ([Math]::Abs($width - ($height * $bounds.Width / $bounds.Height)) -lt 0.15) "Dock indicator preserves natural letter proportions for $code"
            if ($code -eq 'CES') {
                Assert-Check ($width -ge 28.8) 'CES fills the available width of the dock icon'
            }
        }
    }
    finally {
        $naturalGlyphs.Dispose()
        $format.Dispose()
        $font.Dispose()
    }
    foreach ($direction in 'raise', 'lower') {
        $id = "com.jpsoftworks.cmdpal.systemcenter.actions.$direction.volume"
        Assert-Check ($volumeProvider.GetCommandItem($id).Command.Id -ceq $id) "Restore $direction volume without invoking it"
    }

    $service = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.SystemCenterService'))
    $appType = $assembly.GetType('JPSoftworks.SystemCenterExtension.ForegroundApp')
    $app = [Activator]::CreateInstance($appType,@([IntPtr]1,[uint32]42,'C:\Test\Player.exe','Example!Player'))
    $owns = $appType.GetMethod('OwnsSession',$flags)
    Assert-Check ($owns.Invoke($app,@([uint32]42,$null,$null)) -and
        $owns.Invoke($app,@([uint32]43,'C:\Test\Helper.exe','Example!Player')) -and
        $owns.Invoke($app,@([uint32]43,'c:\test\PLAYER.exe',$null))) 'App mute recognizes the foreground process and its other app sessions'
    Assert-Check (!$owns.Invoke($app,@([uint32]43,'C:\Test\Player.exe','Example!Other')) -and
        !$owns.Invoke($app,@([uint32]43,'D:\Other\Player.exe',$null))) 'App mute isolates other packaged apps and same-named executables'
    $shared = [Activator]::CreateInstance($appType,@([IntPtr]1,[uint32]42,'C:\Test\msedgewebview2.exe','Example!Player'))
    Assert-Check (!$owns.Invoke($shared,@([uint32]43,'C:\Test\msedgewebview2.exe',$null))) 'App mute does not group unrelated sessions of a shared host by its executable'
    $paletteApp = [Activator]::CreateInstance($appType,@([IntPtr]2,[uint32]44,'C:\Test\Microsoft.CmdPal.UI.exe',$null))
    Assert-Check ($appType.GetProperty('IsPalette',$flags).GetValue($paletteApp) -and
        !$appType.GetProperty('IsPalette',$flags).GetValue($app)) 'Foreground tracking recognizes CmdPal independently of the window title'
    $trackerType = $assembly.GetType('JPSoftworks.SystemCenterExtension.ForegroundAppTracker')
    $tracker = [Activator]::CreateInstance($trackerType,$true)
    $focus = $trackerType.GetMethod('RecordFocus',$flags)
    $savedApp = $trackerType.GetField('_paletteTarget',$flags)
    $focus.Invoke($tracker,@($paletteApp))
    Assert-Check ($null -eq $savedApp.GetValue($tracker)) 'Opening CmdPal before an app was observed does not select a target'
    $focus.Invoke($tracker,@($app))
    $focus.Invoke($tracker,@($paletteApp))
    $focus.Invoke($tracker,@($paletteApp))
    Assert-Check ($savedApp.GetValue($tracker) -eq $app) 'Focus changes within CmdPal retain the app that preceded it'
    $focus.Invoke($tracker,@($shared))
    Assert-Check ($null -eq $savedApp.GetValue($tracker)) 'Losing palette focus to another app cannot redirect a pending mute command'
    $currentAppPageType = $assembly.GetType('JPSoftworks.SystemCenterExtension.CurrentAppVolumePage')
    $getTargetType = [Func`1].MakeGenericType($appType)
    $targetState = @{ App = $null }
    $getTarget = [Management.Automation.LanguagePrimitives]::ConvertTo({ $targetState.App }.GetNewClosure(), $getTargetType)
    $currentAppPage = [Activator]::CreateInstance($currentAppPageType,@($getTarget,[Action]{ throw 'Unexpected app volume change' }))
    Assert-Check ($currentAppPage.GetContent()[0].Body -ceq 'The previously active app is unavailable.') 'Current app volume explains when there is no target'
    $targetState.App = [Activator]::CreateInstance($appType,@([IntPtr]::Zero,[uint32]42,'C:\Test\Player.exe',$null))
    $appForm = $currentAppPage.GetContent()[0]
    $appInput = ($appForm.TemplateJson | ConvertFrom-Json).body[0]
    Assert-Check ($appInput.type -ceq 'Input.Number' -and $appInput.label -ceq 'Player volume (%)' -and $appInput.min -eq 0 -and $appInput.max -eq 100) 'Current app volume names the captured app and accepts zero through one hundred'
    $targetState.App = $shared
    Assert-Check ($appForm.SubmitForm('{"level":55}').Args.Message -ceq 'Player is no longer available. Open Set current app volume again') 'Current app volume rejects a closed app without retargeting its form'
    $captionState = $service.GetAccessibilityStatus()
    $accessDock = $accessibilityProvider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.accessibility').Command.GetItems()[0]
    Assert-Check ($accessDock.MoreCommands[0].Command.Id -ceq 'com.jpsoftworks.cmdpal.systemcenter.actions.accessibility.settings' -and
        $accessDock.MoreCommands[1] -is [Microsoft.CommandPalette.Extensions.ISeparatorContextItem]) 'Accessibility dock starts with settings and a separate group of switches'
    $accessFixture = [Activator]::CreateInstance($accessDock.Command.GetType(),@($service,$null))
    $updateAccess = $accessFixture.GetType().GetMethod('UpdateStatus',$flags)
    $accessActions = $accessFixture.GetType().GetProperty('DockActions',$flags)
    $accessState = $captionState.GetType().GetMethod('<Clone>$').Invoke($captionState,@())
    $accessState.IsMagnifierAvailable = $true
    $accessState.IsMagnifierOn = $false
    $accessState.IsColorFiltersStateKnown = $false
    $accessState.IsColorFiltersOn = $false
    $accessState.IsMonoAudioStateKnown = $true
    $accessState.IsMonoAudioOn = $true
    $accessState.IsLiveCaptionsAvailable = $false
    $accessState.IsScreenTintOn = $false
    $null = $updateAccess.Invoke($accessFixture,@($accessState))
    $accessMenu = $accessActions.GetValue($accessFixture)
    $magnifierAction = $accessMenu | Where-Object Title -ceq 'Toggle Magnifier'
    Assert-Check ($magnifierAction.Command.Name -ceq 'Turn on' -and 'Toggle live captions' -cnotin $accessMenu.Title -and
        'Toggle color filters' -cnotin $accessMenu.Title -and 'Toggle mono audio' -notin $accessMenu.Title) 'Accessibility dock offers adjustable features only'
    $screenTintAction = $accessMenu | Where-Object Title -ceq 'Toggle screen tint'
    Assert-Check ($screenTintAction.Command.Name -ceq 'Turn on' -and
        [IO.Path]::GetFileName($screenTintAction.Command.Icon.Light.Icon) -ceq 'ScreenTint-Unchecked-Light.svg' -and
        [IO.Path]::GetFileName($screenTintAction.Command.Icon.Dark.Icon) -ceq 'ScreenTint-Unchecked-Dark.svg') 'Screen tint uses unchecked SVGs in both themes'
    $buildAccess = $accessFixture.GetType().GetMethod('BuildItems',$flags)
    $accessRows = $buildAccess.Invoke($accessFixture,@($accessState,$false))
    Assert-Check ('Screen tint' -cin $accessRows.Title -and
        !($accessRows | Where-Object { $_.Command.Name -cin 'Turn on','Turn off' -and $_.Tags.Count })) 'Accessibility toggles omit redundant state tags'
    $magnifierRow = $accessRows | Where-Object Title -ceq 'Magnifier'
    Assert-Check ($magnifierRow.Subtitle -ceq 'Off' -and [string]::IsNullOrEmpty($magnifierRow.MoreCommands[0].Subtitle) -and
        ($accessRows | Where-Object Title -ceq 'Color filters').Subtitle -ceq 'State unavailable - Change in Windows Settings' -and
        ($accessRows | Where-Object Title -ceq 'Mono audio').Subtitle -ceq 'On - Change in Windows Settings') 'Accessibility subtitles show state and the Settings route'
    $effectState = $accessState.GetType().GetMethod('<Clone>$').Invoke($accessState,@())
    $effectState.IsColorFiltersStateKnown = $true
    $effectState.IsScreenTintOn = $true
    $effectRows = $buildAccess.Invoke($accessFixture,@($effectState,$true))
    $settingsRows = $buildAccess.Invoke($accessFixture,@($effectState,$false))
    Assert-Check (($effectRows | Where-Object Title -ceq 'Color filters').Subtitle -ceq 'Off - Enabling turns off Screen tint' -and
        ($settingsRows | Where-Object Title -ceq 'Color filters').Subtitle -ceq 'Off - Change in Windows Settings') 'Color filters warn about Screen tint on the direct turn-on action'
    $effectState.IsScreenTintOn = $false
    $effectState.IsColorFiltersOn = $true
    $effectRows = $buildAccess.Invoke($accessFixture,@($effectState,$true))
    Assert-Check (($effectRows | Where-Object Title -ceq 'Screen tint').Subtitle -ceq 'Off - Enabling turns off Color filters' -and
        ($effectRows | Where-Object Title -ceq 'Color filters').Subtitle -ceq 'On') 'Screen tint warns about turning off Color filters'
    $accessState = $accessState.GetType().GetMethod('<Clone>$').Invoke($accessState,@())
    $accessState.IsMagnifierOn = $true
    $accessState.IsScreenTintOn = $true
    $null = $updateAccess.Invoke($accessFixture,@($accessState))
    Assert-Check ([object]::ReferenceEquals($accessMenu,$accessActions.GetValue($accessFixture)) -and
        $magnifierAction.Command.Name -ceq 'Turn off') 'An open accessibility menu follows the live switch command in place'
    Assert-Check ($screenTintAction.Command.Name -ceq 'Turn off' -and
        [IO.Path]::GetFileName($screenTintAction.Command.Icon.Light.Icon) -ceq 'ScreenTint-Checked-Light.svg' -and
        [IO.Path]::GetFileName($screenTintAction.Command.Icon.Dark.Icon) -ceq 'ScreenTint-Checked-Dark.svg') 'Screen tint uses checked SVGs in both themes'
    $accessState = $accessState.GetType().GetMethod('<Clone>$').Invoke($accessState,@())
    $accessState.IsMagnifierAvailable = $false
    $accessState.IsLiveCaptionsAvailable = $true
    $null = $updateAccess.Invoke($accessFixture,@($accessState))
    $accessMenu = $accessActions.GetValue($accessFixture)
    Assert-Check ('Toggle Magnifier' -cnotin $accessMenu.Title -and 'Toggle live captions' -cin $accessMenu.Title) 'Accessibility dock rebuilds when available controls change'
    $createDockToggle = $accessFixture.GetType().GetMethod('CreateDockToggle',$static)
    $featureRows = [Microsoft.CommandPalette.Extensions.IListItem[]]::new(1)
    $readFeatures = [System.Management.Automation.LanguagePrimitives]::ConvertTo({ ,$featureRows },$createDockToggle.GetParameters()[2].ParameterType)
    $hide = [Func[Microsoft.CommandPalette.Extensions.Toolkit.CommandResult]] { [Microsoft.CommandPalette.Extensions.Toolkit.CommandResult]::Hide() }
    $featureRows[0] = $actionItem.Invoke($null,@('Fixture','','Visual','Turn on',$hide,$null,'fixture.toggle'))
    $dockToggle = $createDockToggle.Invoke($null,@('fixture.toggle','Fixture',$readFeatures))
    $firstAction = $dockToggle.Invoke()
    $featureRows[0] = $actionItem.Invoke($null,@('Fixture','','Visual','Turn off',$keepOpen,$null,'fixture.toggle'))
    Assert-Check ($firstAction.Kind -eq 'Hide' -and $dockToggle.Invoke().Kind -eq 'KeepOpen') 'The same open dock toggle resolves the current direction on every click'
    $featureRows[0] = $actionItem.Invoke($null,@('Fixture','','Visual','Settings',$throws,$null,'fixture.toggle'))
    $unavailableToggle = $dockToggle.Invoke()
    Assert-Check ($unavailableToggle.Args.Message -ceq 'Fixture cannot be toggled right now' -and
        $unavailableToggle.Args.Result.Kind -eq 'KeepOpen') 'A dock toggle that became settings-only reports the change and keeps the menu open'
    $captionStatus = if (!$captionState.IsLiveCaptionsAvailable) { 'Unavailable' } elseif ($captionState.IsLiveCaptionsOn) { 'On' } else { 'Off' }
    Assert-Check ($accessibilityProvider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.captions.toggle').Subtitle -ceq $captionStatus) 'Home live captions reports the current availability and state'
    $presentation = $assembly.GetType('JPSoftworks.SystemCenterExtension.DisplayControls').GetMethod('GetPresentationState',$static).Invoke($null,@())
    $presentationStatus = if ($null -eq $presentation.Enabled) { 'Unavailable' } elseif ($presentation.Enabled) { 'On' } else { 'Off' }
    Assert-Check ($provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.presentation.toggle').Subtitle -ceq $presentationStatus) 'Home presentation mode reports the Windows state'

    $brightness = $assembly.GetType('JPSoftworks.SystemCenterExtension.DisplayBrightness')
    $displayTargets = $brightness.GetMethod('Read',$static).Invoke($null,@())
    $brightnessItem = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.display.brightness')
    $brightnessRows = $brightnessItem.Command.GetItems()
    Assert-Check ($brightnessItem.Command -is [Microsoft.CommandPalette.Extensions.IDynamicListPage] -and
        $brightnessItem.Subtitle -ceq $brightness.GetMethod('Summary',$static).Invoke($null,@(,$displayTargets))) 'Home opens the brightness picker and reports the Windows display query'
    if ($displayTargets.Length -eq 1) {
        Assert-Check ($brightnessRows[-1].Subtitle -ceq "Current brightness $($displayTargets[0].Current)%") 'Brightness shows the actual panel percentage'
    } elseif (!$displayTargets.Length) {
        Assert-Check ($brightnessRows.Count -eq 1 -and $brightnessRows[0].Command.GetType().Name -ceq 'NoOpCommand' -and
            $brightnessRows[0].Title -ceq $brightnessItem.Subtitle) 'Brightness explains an unavailable display without a write action'
    }

    $btType = $assembly.GetType('JPSoftworks.SystemCenterExtension.BrightnessTarget')
    $panels = [Array]::CreateInstance($btType,2)
    $panels[0] = [Activator]::CreateInstance($btType,@('DISPLAY\FixtureA\0',25,[byte[]]@(0,25,100)))
    $panels[1] = [Activator]::CreateInstance($btType,@('DISPLAY\FixtureB\0',37,[byte[]]@(0,37,100)))
    $panelState = @{ Targets = $panels[0..0]; Writes = [Collections.Generic.List[string]]::new() }
    $getPanels = [Management.Automation.LanguagePrimitives]::ConvertTo({ ,$panelState.Targets }.GetNewClosure(), [Func`1].MakeGenericType($btType.MakeArrayType()))
    $setPanel = [Func[string,int,Microsoft.CommandPalette.Extensions.Toolkit.CommandResult]]{
        param($instance, $level)
        $panelState.Writes.Add("$instance=$level")
        return [Microsoft.CommandPalette.Extensions.Toolkit.CommandResult]::GoBack()
    }
    $picker = [Activator]::CreateInstance($brightnessItem.Command.GetType(),$flags,$null,@($getPanels,$setPanel,$null),$null)
    $choices = $picker.GetItems()
    $expectedChoices = '0%','25%','50%','75%','100%','Custom brightness...'
    Assert-Check (($choices.Title -join ',') -ceq ($expectedChoices -join ',') -and
        $choices[1].Subtitle -ceq 'Current brightness') 'Brightness lists five ordered presets, the current level and custom entry'
    foreach ($choice in $choices[0..4]) { $null = $choice.Command.Invoke() }
    Assert-Check (($panelState.Writes -join ',') -ceq ((0,25,50,75,100 | ForEach-Object { "$($panels[0].Instance)=$_" }) -join ',')) 'Each brightness preset sends its percentage to the selected display'

    $changedResults = [Collections.Generic.List[int]]::new()
    $picker.add_ItemsChanged({ param($sender, $change) $changedResults.Add($change.TotalItems) })
    $picker.SearchText = ' 42 % '
    $typed = $picker.GetItems()
    Assert-Check ($changedResults.Count -gt 0 -and $typed.Count -eq 1 -and $typed[0].Title -ceq '42%' -and
        $typed[0].Command.Invoke().Kind -eq 'GoBack' -and $panelState.Writes[-1] -ceq "$($panels[0].Instance)=42") 'Typing a custom brightness refreshes the list and applies that percentage'
    $picker.SearchText = '25'
    Assert-Check ($picker.GetItems().Count -eq 1 -and $picker.GetItems()[0].Title -ceq '25%') 'Typing a preset produces a single result'

    $custom = $choices[-1].Command
    Assert-Check ($custom -is [Microsoft.CommandPalette.Extensions.IParametersPage] -and $custom.Parameters[1].NeedsValue) 'Custom brightness opens a parameter page ready for input'
    $percentage = $custom.Parameters[1]
    $parameterChanges = [Collections.Generic.List[string]]::new()
    $percentage.add_PropChanged({ param($sender, $change) $parameterChanges.Add($change.PropertyName) })
    $beforeInvalid = $panelState.Writes.Count
    foreach ($invalid in '-1','101','42.5','abc','25%%','%') {
        $picker.SearchText = $invalid
        $percentage.Text = $invalid
        $result = $custom.Command.Command.Invoke()
        Assert-Check ($picker.GetItems()[0].Command.GetType().Name -ceq 'NoOpCommand' -and $percentage.NeedsValue -and
            $result.Args.Result.Kind -eq 'KeepOpen' -and $result.Args.Message -like 'Enter a whole number*' -and
            $panelState.Writes.Count -eq $beforeInvalid) "Invalid brightness '$invalid' cannot be applied from either entry point"
    }
    foreach ($level in 0,42,100) {
        $parameterChanges.Clear()
        $percentage.Text = " $level% "
        Assert-Check (($level -ne 0 -or 'NeedsValue' -in $parameterChanges) -and !$percentage.NeedsValue -and $custom.Command.Command.Invoke().Kind -eq 'GoBack' -and
            $panelState.Writes[-1] -ceq "$($panels[0].Instance)=$level") "The brightness parameter applies $level percent to the selected display"
    }
    $picker.SearchText = ''
    Assert-Check (($picker.GetItems().Title -join ',') -ceq ($expectedChoices -join ',')) 'Clearing the brightness search restores the presets'

    $panelState.Targets = $panels
    $displays = $picker.GetItems()
    Assert-Check ($displays.Count -eq 2 -and $displays[0].Title -ceq 'Display 1 (FixtureA)' -and
        $displays[1].Command -is [Microsoft.CommandPalette.Extensions.IDynamicListPage] -and
        $displays[1].Subtitle -ceq 'Current brightness 37%') 'Multiple panels require a display choice and show their current brightness'
    $picker.SearchText = 'FixtureB'
    Assert-Check (($picker.GetItems().Title -join '|') -ceq 'Display 2 (FixtureB)') 'Brightness search filters multiple displays by name'
    $picker.SearchText = ''
    $selected = $displays[1].Command
    $panelState.Targets = $panels[1..0]
    $selected.SearchText = '61'
    $changedResults.Clear()
    $null = $selected.GetItems()[0].Command.Invoke()
    Assert-Check ($panelState.Writes[-1] -ceq "$($panels[1].Instance)=61" -and -2 -in $changedResults) 'Reordering displays keeps the selected brightness target and applying refreshes the display list'
    $panelState.Targets = $panels[0..0]
    Assert-Check ($selected.GetItems()[0].Title -like '*no longer available*' -and
        $selected.GetItems()[0].Command.GetType().Name -ceq 'NoOpCommand') 'A disconnected brightness picker cannot redirect to a remaining display'
    $stale = $brightness.GetMethod('Set',$static).Invoke($null,@($panels[1].Instance,61))
    Assert-Check (!$stale.Item1 -and $stale.Item2 -like '*no longer available*') 'The brightness setter revalidates the display before writing'
    $picker.SearchText = '42'
    $panelState.Targets = [Array]::CreateInstance($btType,0)
    Assert-Check ($picker.GetItems()[0].Title -ceq 'No adjustable displays' -and
        $picker.GetItems()[0].Command.GetType().Name -ceq 'NoOpCommand') 'A percentage cannot be applied without an adjustable display'
    $panelState.Targets = $null
    Assert-Check ($picker.GetItems()[0].Title -ceq 'Brightness status unavailable' -and
        $picker.GetItems()[0].Command.GetType().Name -ceq 'NoOpCommand') 'Unavailable brightness data explains why there are no actions'

    $usbApi = $assembly.GetType('JPSoftworks.SystemCenterExtension.UsbDrives')
    $usbDrives = $usbApi.GetMethod('Read',$static).Invoke($null,@())
    $usbPicker = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.usb.eject').Command
    $usbRows = $usbPicker.GetItems()
    $usbHome = @($systemToolsProvider.TopLevelCommands() | Where-Object { $_.Command.Id -like 'com.jpsoftworks.cmdpal.systemcenter.actions.usb.eject.*' })
    $expectedUsbTitles = @($usbDrives | ForEach-Object { "Eject USB drive - $($_.Volumes)" })
    Assert-Check (!(Compare-Object $expectedUsbTitles @($usbHome | ForEach-Object Title))) 'Home lists one direct command per eligible USB disk'
    foreach ($row in $usbHome) {
        Assert-Check ($row.Command.PSObject.Methods['Invoke'] -and !$row.Subtitle -and
            $provider.GetCommandItem($row.Command.Id).Title -ceq $row.Title) "Restore mounted disk $($row.Title)"
    }
    if ($usbDrives.Count) {
        Assert-Check (!(Compare-Object @($usbDrives.Volumes) @($usbRows.Title))) 'Eject USB picker lists the mounted USB disks'
    } else {
        Assert-Check ($usbRows[0].Title -ceq 'No mounted USB drives available to eject') 'Eject USB picker reports no eligible drives'
    }
    $diskType = $assembly.GetType('JPSoftworks.SystemCenterExtension.UsbDrive')
    $fixtureDisks = [Array]::CreateInstance($diskType,1)
    $usbCommands = $usbPicker.GetType().GetMethod('HomeCommands',$flags)
    $fixtureDisks[0] = [Activator]::CreateInstance($diskType,@('fixture','id','node','USB disk','Backup (E:), Data (F:)'))
    $usbItems = $usbCommands.Invoke($usbPicker,@(,$fixtureDisks))
    Assert-Check ($usbItems.Count -eq 1 -and $usbItems[0].Title -ceq 'Eject USB drive - Backup (E:), Data (F:)' -and
        !$usbItems[0].Subtitle -and $usbItems[0].Command.Invoke().Args.Message -like '*changed or was removed*') 'A multi-volume disk has one direct action that revalidates its target'
    $fixtureDisks[0] = [Activator]::CreateInstance($diskType,@('FIXTURE','id','node','USB disk','Archive (G:)'))
    $renamed = $usbCommands.Invoke($usbPicker,@(,$fixtureDisks))[0]
    $fixtureDisks[0] = [Activator]::CreateInstance($diskType,@('fixture','replacement','node','USB disk','Backup (E:), Data (F:)'))
    $replacement = $usbCommands.Invoke($usbPicker,@(,$fixtureDisks))[0]
    Assert-Check ($usbItems[0].Command.Id -ceq $renamed.Command.Id -and $usbItems[0].Command.Id -cne $replacement.Command.Id -and
        $null -eq $provider.GetCommandItem($usbItems[0].Command.Id)) 'USB pins follow disk identity across label and letter changes and never resolve to a replacement'
    $vetoMessage = $usbApi.GetMethod('VetoMessage',$static)
    $vetoType = $vetoMessage.GetParameters()[0].ParameterType
    Assert-Check ($vetoMessage.Invoke($null,@([Enum]::Parse($vetoType,'PNP_VetoWindowsApp'),'Editor')) -ceq 'Editor is using the drive.' -and
        $vetoMessage.Invoke($null,@([Enum]::Parse($vetoType,'PNP_VetoOutstandingOpen'),'')) -like '*Close open files*') 'USB ejection explains named and unnamed file-in-use vetoes'
    $status = $service.GetAudioStatus($true)
    foreach ($direction in 'output','input') {
        $picker = $provider.GetCommandItem("com.jpsoftworks.cmdpal.systemcenter.page.audio.$direction")
        $rows = $picker.Command.GetItems()
        $devices = if ($direction -ceq 'output') { $status.OutputDevices } else { $status.InputDevices }
        $default = if ($direction -ceq 'output') { $status.DefaultOutputName ?? 'No default playback device' }
            else { $status.DefaultInputName ?? 'No default input device' }
        Assert-Check ($picker.Subtitle -ceq $default) "Home $direction picker shows the default device"
        if ($devices.Count) {
            $roleRows = @($rows | Where-Object { $_.Command.Name -ceq 'Media and calls' -and
                'Use for media' -cin $_.MoreCommands.Title -and 'Use for calls' -cin $_.MoreCommands.Title })
            Assert-Check ($roleRows.Count -eq $devices.Count -and !(Compare-Object @($devices.Name) @($roleRows.Title))) "Home $direction picker lists matching devices with media and calls choices"
            for ($index = 0; $index -lt $devices.Count; $index++) {
                $enabled = $devices[$index].EnhancementsEnabled
                $effectsCommand = $roleRows[$index].MoreCommands | Where-Object Title -like 'Turn * audio enhancements'
                $matchesState = if ($null -eq $enabled) { !$effectsCommand } else {
                    $state = if ($enabled) { 'on' } else { 'off' }
                    $target = if ($enabled) { 'off' } else { 'on' }
                    $roleRows[$index].Subtitle.Contains("Audio enhancements $state") -and
                        $effectsCommand.Title -ceq "Turn $target audio enhancements"
                }
                Assert-Check $matchesState "Home $direction device $index shows the audio enhancements action when supported"
                $listening = $devices[$index].ListenToThisDeviceEnabled
                $listenCommand = $roleRows[$index].MoreCommands | Where-Object Title -like 'Turn * Listen to this device'
                $matchesListening = if ($direction -ceq 'output' -or $null -eq $listening) { !$listenCommand } else {
                    $state = if ($listening) { 'on' } else { 'off' }
                    $target = if ($listening) { 'off' } else { 'on' }
                    $roleRows[$index].Subtitle.Contains("Listen to this device is $state") -and
                        $listenCommand.Title -ceq "Turn $target Listen to this device"
                }
                Assert-Check $matchesListening "Home $direction device $index shows Listen to this device only for a supported input"
            }
        } else {
            Assert-Check ($rows.Count -eq 1 -and $rows[0].Title -ceq "No $direction devices found") "Home $direction picker reports no devices"
        }
    }
    $manager = $assembly.GetType('JPSoftworks.SystemCenterExtension.AudioDeviceManager')
    $flowType = $assembly.GetType('JPSoftworks.SystemCenterExtension.AudioDeviceManager+EDataFlow')
    $micBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.microphone')
    $micItem = $micBand.Command.GetItems()[0]
    Assert-Check ($micBand.Title -ceq 'System Center - Microphone mute' -and
        $provider.GetCommandItem($micItem.Command.Id).Title -ceq 'Toggle microphone mute' -and
        $micItem.Command.PSObject.Methods['Invoke']) 'Restore the one-click microphone dock action independently of the volume page'
    $micType = $assembly.GetType('JPSoftworks.SystemCenterExtension.MicrophoneStatus')
    $activityType = $assembly.GetType('JPSoftworks.SystemCenterExtension.MicrophoneActivity')
    $summarize = $activityType.GetMethod('FromSessions',$static)
    $known = $summarize.Invoke($null,@([string[]]@('Teams','Browser','Teams'),$true))
    $idle = $summarize.Invoke($null,@([string[]]@(),$true))
    $unknown = $summarize.Invoke($null,@([string[]]@(''),$true))
    $mixed = $summarize.Invoke($null,@([string[]]@('Teams',''),$false))
    $incomplete = $summarize.Invoke($null,@([string[]]@(),$false))
    Assert-Check ($known.InUse -eq $true -and $known.Applications -ceq 'Browser, Teams') 'Microphone activity lists distinct apps in a stable order'
    Assert-Check ($unknown.InUse -eq $true -and !$unknown.Applications -and $mixed.Applications -ceq 'Teams and an unidentified app') 'Microphone activity preserves unnamed active sessions'
    Assert-Check ($idle.InUse -eq $false -and $null -eq $incomplete.InUse) 'Microphone activity distinguishes an idle input from an incomplete read'
    $micProbe = [JPSoftworks.SystemCenterExtension.SystemCenterExtensionCommandsProvider]::new()
    try {
        $audioFeature = $micProbe.GetType().GetField('_audio',$flags).GetValue($micProbe)
        $audioFeatureType = $audioFeature.GetType()
        $apply = $audioFeatureType.GetMethod('UpdateMicrophoneVisuals',$flags)
        $probeItem = $audioFeatureType.GetField('_dockMicrophoneItem',$flags).GetValue($audioFeature)
        $probeBand = $audioFeatureType.GetProperty('MicrophoneBand',$flags).GetValue($audioFeature)
        $probeQuickPage = $micProbe.GetType().GetField('_quickControlsPage',$flags).GetValue($micProbe)
        $quickMic = $probeQuickPage.GetItems() | Where-Object Title -ceq 'Microphone mute'
        $homeMic = $audioFeatureType.GetField('_homeMicrophoneItem',$flags).GetValue($audioFeature)
        $homeActivity = $audioFeatureType.GetField('_homeMicrophoneActivityItem',$flags).GetValue($audioFeature)
        $primary = $probeItem.Command
        $commandChanges = [Collections.Generic.List[string]]::new()
        $primary.add_PropChanged({ param($sender, $change) $commandChanges.Add($change.PropertyName) })
        foreach ($case in @(
            @('capture','Test microphone',$true,'Muted','Unmute microphone',0xEC54,0xE720,'Microphone - Muted - Activity unavailable - Test microphone'),
            @('capture','Test microphone',$false,'Unmuted','Mute microphone',0xE720,0xEC54,'Microphone - Unmuted - Activity unavailable - Test microphone'),
            @('capture','Test microphone',$null,'Mic','Open sound settings',0xEC56,0xE713,'Microphone - Mute state unavailable - Activity unavailable - Test microphone - Open Sound settings'),
            @($null,$null,$null,'Mic','Open sound settings',0xEC56,0xE713,'No default microphone - Open Sound settings'))) {
            $id, $name, $muted, $title, $action, $stateGlyph, $actionGlyph, $tooltip = $case
            $previousAction = $primary.Name
            $commandChanges.Clear()
            $testMic = [Activator]::CreateInstance($micType,@($id,$name,$muted))
            $null = $apply.Invoke($audioFeature,@($testMic))
            $homeStatus = if (!$id) { 'No default input device' } elseif ($null -eq $muted) { "Mute state unavailable - $name" } else { "$title - $name" }
            Assert-Check ($homeMic.Title -ceq 'Toggle microphone mute' -and $homeMic.Subtitle -ceq $homeStatus -and
                $homeMic.Icon.Light.Icon -ceq [string][char]$stateGlyph -and [object]::ReferenceEquals($homeMic.Command,$primary)) "Home microphone command stays searchable with status '$homeStatus'"
            Assert-Check ($probeItem.Title -ceq $title -and $probeItem.Icon.Light.Icon -ceq [string][char]$stateGlyph -and
                $probeItem.Subtitle -ceq $tooltip -and $probeBand.Subtitle -ceq $tooltip -and $quickMic.Tags[0].ToolTip -ceq $tooltip -and
                [object]::ReferenceEquals($probeItem.Command,$primary) -and [object]::ReferenceEquals($quickMic.Command,$primary) -and
                $primary.Name -ceq $action -and $primary.Icon.Dark.Icon -ceq [string][char]$actionGlyph) "Microphone dock state and primary action for '$homeStatus'"
            if ($action -cne $previousAction) {
                Assert-Check ($commandChanges.Contains('Name') -and $commandChanges.Contains('Icon')) "Open microphone menu receives the '$action' name and icon"
            }
        }
        Assert-Check ($homeActivity.Subtitle -ceq 'No default input device') 'Home microphone activity reports a missing input'
        $applyMicDevices = $audioFeatureType.GetMethod('UpdateMicrophoneDockActions',$flags)
        $micDevices = [Array]::CreateInstance($audioDeviceType,2)
        $micDevices[0] = [Activator]::CreateInstance($audioDeviceType,@('fixture-media-input','USB microphone',$true,$false))
        $micDevices[1] = [Activator]::CreateInstance($audioDeviceType,@('fixture-call-input','Headset microphone',$false,$true))
        $null = $applyMicDevices.Invoke($audioFeature,@(,$micDevices))
        $micMenu = $probeBand.Command.GetItems()[0].MoreCommands
        $micTools = 'Open microphone privacy settings|Open audio controls|Troubleshoot sound problems||Toggle microphone access for this user'
        $mediaPrivacy = $micProbe.GetType().GetField('_mediaPrivacy',$flags).GetValue($micProbe)
        $userAccess = $mediaPrivacy.GetType().GetProperty('UserMicrophoneAccess',$flags).GetValue($mediaPrivacy)
        Assert-Check (($micMenu.Title -join '|') -ceq "$micTools||USB microphone|Headset microphone" -and
            $micMenu[0].Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] -and
            $micMenu[2].Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] -and
            [object]::ReferenceEquals($micMenu[4].Command,$userAccess.Command) -and
            $micMenu[-2].Subtitle -ceq 'Default for media' -and $micMenu[-1].Subtitle -ceq 'Default for calls' -and
            $micMenu[-2].Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] -and
            $micMenu[-1].Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand]) 'Microphone dock groups settings, privacy switch and available inputs'
        $remainingMic = [Array]::CreateInstance($audioDeviceType,1)
        $remainingMic[0] = [Activator]::CreateInstance($audioDeviceType,@('fixture-call-input','Headset microphone',$true,$true))
        $null = $applyMicDevices.Invoke($audioFeature,@(,$remainingMic))
        Assert-Check (($probeItem.MoreCommands.Title -join '|') -ceq "$micTools||Headset microphone" -and
            $probeItem.MoreCommands[-1].Subtitle -ceq 'Default for media and calls' -and
            [object]::ReferenceEquals($probeItem.MoreCommands,$quickMic.MoreCommands)) 'Microphone dock and Quick controls refresh after inputs and defaults change'
        $null = $applyMicDevices.Invoke($audioFeature,@(,$noDevices))
        Assert-Check (($probeItem.MoreCommands.Title -join '|') -ceq $micTools) 'Microphone dock keeps privacy and troubleshooting with no active inputs'
        $testMic = [Activator]::CreateInstance($micType,@('capture','Test microphone',$false))
        $activityProperty = $micType.GetProperty('Activity')
        foreach ($case in @(
            @($known,'In use by Browser, Teams',0xF12E),
            @($mixed,'In use by Teams and an unidentified app',0xF12E),
            @($unknown,'In use - app unidentified',0xF12E),
            @($idle,'No active session',0xE720),
            @($incomplete,'Activity unavailable',0xE720))) {
            $nextMic = [Activator]::CreateInstance($micType,@($testMic.Id,$testMic.Name,$testMic.IsMuted))
            $activityProperty.SetValue($nextMic,$case[0])
            $null = $apply.Invoke($audioFeature,@($nextMic))
            $expectedTitle = if ($case[0].InUse) { 'Listening' } else { 'Unmuted' }
            Assert-Check ($probeItem.Title -ceq $expectedTitle -and $probeItem.Subtitle -ceq "Microphone - Unmuted - $($case[1]) - Test microphone" -and
                $probeBand.Subtitle -ceq $probeItem.Subtitle -and $probeItem.Icon.Light.Icon -ceq [string][char]$case[2] -and
                $probeBand.Icon.Dark.Icon -ceq $probeItem.Icon.Light.Icon -and $primary.Name -ceq 'Mute microphone' -and
                $primary.Icon.Light.Icon -ceq [string][char]0xEC54) "Microphone activity tooltip $($case[1])"
            $activityResult = $homeActivity.Command.Invoke()
            Assert-Check ($homeActivity.Subtitle -ceq "$($case[1]) - Test microphone" -and $activityResult.Args.Message -ceq $homeActivity.Subtitle -and
                $activityResult.Args.Result.Kind -eq 'KeepOpen') "Read-only Home microphone activity $($case[1])"
        }
        $testMic = [Activator]::CreateInstance($micType,@('capture','Test microphone',$true))
        $activityProperty.SetValue($testMic,$known)
        $null = $apply.Invoke($audioFeature,@($testMic))
        Assert-Check ($probeItem.Title -ceq 'Muted' -and $probeItem.Subtitle -ceq 'Microphone - Muted - In use by Browser, Teams - Test microphone' -and
            $probeItem.Icon.Light.Icon -ceq [string][char]0xEC54 -and $primary.Name -ceq 'Unmute microphone' -and
            $primary.Icon.Light.Icon -ceq [string][char]0xE720) 'Muted microphone still identifies apps holding a capture session'
        Assert-Check ([object]::ReferenceEquals($quickMic.Command,$probeItem.Command)) 'Quick controls uses the updated microphone command'
        Assert-Check ([string]::IsNullOrEmpty($quickMic.Subtitle) -and $quickMic.Tags.Count -eq 1 -and
            $quickMic.Tags[0].Text -ceq 'Muted' -and $quickMic.Tags[0].ToolTip -ceq $probeItem.Subtitle) 'Quick controls shows the microphone state in a tag with activity details'
    } finally { $micProbe.Dispose() }
    $mic = $status.Microphone
    if ($null -ne $mic.IsMuted) {
        $action = if ($mic.IsMuted) {'Unmute microphone'} else {'Mute microphone'}
        $state = if ($mic.IsMuted) {'Muted'} else {'Unmuted'}
        $actionGlyph = if ($mic.IsMuted) {[char]0xE720} else {[char]0xEC54}
        $until = [DateTime]::UtcNow.AddSeconds(6)
        do {
            if ($micItem.Subtitle.StartsWith("Microphone - $state - ") -and $micItem.Subtitle.EndsWith(" - $($mic.Name)")) {break}
            Start-Sleep -Milliseconds 50
        } while ([DateTime]::UtcNow -lt $until)
        $glyph = if ($mic.IsMuted) {[char]0xEC54} elseif ($micItem.Subtitle -clike 'Microphone - Unmuted - In use*') {[char]0xF12E} else {[char]0xE720}
        $expectedTitle = if ($mic.IsMuted) { 'Muted' } elseif ($glyph -eq [char]0xF12E) { 'Listening' } else { 'Unmuted' }
        Assert-Check ($micItem.Title -ceq $expectedTitle -and $micItem.Command.Name -ceq $action -and $micItem.Command.Icon.Dark.Icon -ceq [string]$actionGlyph -and
            $micItem.Subtitle.StartsWith("Microphone - $state - ") -and $micBand.Subtitle -ceq $micItem.Subtitle -and $micBand.Subtitle.Contains($mic.Name) -and
            $micItem.Icon.Dark.Icon -ceq [string]$glyph -and $micBand.Icon.Light.Icon -ceq [string]$glyph) 'Microphone dock action and both glyphs match the Windows capture endpoint'
        $observer = $manager.GetMethod('ObserveVolume',$static).Invoke($null,@([Action][Threading.Thread]::MemoryBarrier,[Enum]::Parse($flowType,'Capture'),$mic.Id))
        try { Assert-Check ($null -ne $observer) 'Subscribe to mute changes on the displayed capture endpoint' } finally { if ($observer) { $observer.Dispose() } }
    }
    $rejected = $manager.GetMethod('SetMicrophoneMute',$static).Invoke($null,@(('missing-' + [Guid]::NewGuid().ToString()),$true))
    Assert-Check ($rejected -like '*changed or is unavailable*') 'A stale microphone command cannot change a different default endpoint'
    if ($status.IsAvailable -or $RequireAudio) {
        Assert-Check ($status.IsAvailable -and $status.VolumePercent -in (0..100)) 'Read master volume'
        $subscribe = $assembly.GetType('JPSoftworks.SystemCenterExtension.AudioDeviceManager').GetMethod('ObserveVolume', $static)
        $observer = $subscribe.Invoke($null, @([Action][Threading.Thread]::MemoryBarrier,[Enum]::Parse($flowType,'Render'),$null))
        try {
            Assert-Check ($null -ne $observer) 'Subscribe to live Windows volume changes'
        } finally {
            if ($observer) { $observer.Dispose() }
        }
        $audioItem = $audioBand.Command.GetItems()[0]
        $volume = "$($status.VolumePercent)%"
        $expectedTitle = if ($status.IsMuted) { 'Muted' } else { $volume }
        $homeVolume = if ($status.IsMuted) { "$volume muted" } else { $volume }
        if ($status.DefaultOutputName) { $homeVolume += " - $($status.DefaultOutputName)" }
        $output = if ($status.DefaultOutputName) { $status.DefaultOutputName } else { 'Default output' }
        $expectedSubtitle = if ($status.IsMuted) { "Volume - $volume - $output" } else { "Volume - $output" }
        $ready = [Diagnostics.Stopwatch]::StartNew()
        do {
            if ($audioItem.Title -ceq $expectedTitle -and $audioItem.Subtitle -ceq $expectedSubtitle) { break }
            Start-Sleep -Milliseconds 50
        } while ($ready.Elapsed.TotalSeconds -lt 5)
        Assert-Check ($audioItem.Title -ceq $expectedTitle -and $audioItem.Subtitle -ceq $expectedSubtitle) 'Audio dock pairs a compact title with the playback device'
        foreach ($volumeTitle in 'Volume up', 'Volume down', 'Set volume...') {
            $volumeRow = $homeCommands | Where-Object Title -ceq $volumeTitle
            Assert-Check ($volumeRow.Subtitle -ceq $homeVolume) "Home shows current volume and output for $volumeTitle"
        }
        $defaultOutputs = @($status.OutputDevices | Where-Object IsDefault)
        Assert-Check ($defaultOutputs.Count -eq 1) 'Resolve default playback endpoint in active device list'
        $defaultRow = $audioRows | Where-Object { $_.Title -ceq $defaultOutputs[0].Name -and $_.Section -eq 'Output devices' } | Select-Object -First 1
        Assert-Check ($defaultRow.Subtitle.Contains('media') -and 'Use for calls' -in $defaultRow.MoreCommands.Title -and
            'Use for media' -in $defaultRow.MoreCommands.Title) 'Default output exposes separate media and call roles'
    }
    else {
        Write-Output 'SKIP No default audio endpoint in this session'
    }

    $networkRows = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.network').Command.GetItems()
    foreach ($action in 'connect', 'disconnect') {
        $id = "com.jpsoftworks.cmdpal.systemcenter.page.vpn.$action"
        $vpnPage = $provider.GetCommandItem($id).Command
        $vpnRows = $vpnPage.GetItems()
        Assert-Check ($vpnRows.Count -ge 2 -and 'Open VPN settings' -cin $vpnRows.Title -and
            [object]::ReferenceEquals(($networkRows | Where-Object { $_.Command.Id -ceq $id }).Command, $vpnPage)) "Home and Network open the same VPN $action picker"
    }
    $vpnType = $assembly.GetType('JPSoftworks.SystemCenterExtension.VpnEndpoint')
    $vpnId = [guid]::NewGuid()
    function New-VpnFixture($book, $profileId, [IntPtr]$handle = [IntPtr]::Zero, [guid]$sessionId = [guid]::Empty, [string]$name = 'Work VPN', [bool]$allUsers = $false) {
        [Activator]::CreateInstance($vpnType,@($name, $book, $profileId, $allUsers, $handle, $sessionId))
    }
    $vpn = New-VpnFixture 'user.pbk' $vpnId
    $sameVpn = $vpnType.GetMethod('SameProfile',$flags)
    Assert-Check ($sameVpn.Invoke($vpn,@((New-VpnFixture 'USER.PBK' $vpnId))) -and
        !$sameVpn.Invoke($vpn,@((New-VpnFixture 'all-users.pbk' $vpnId))) -and
        !$sameVpn.Invoke($vpn,@((New-VpnFixture 'user.pbk' ([guid]::NewGuid()))))) 'VPN selection distinguishes phonebooks and a replaced profile'
    $connectId = $assembly.GetType('JPSoftworks.SystemCenterExtension.VpnConnectionsPage').GetMethod('ConnectId', $static)
    $pinnedProfile = $connectId.Invoke($null, @($vpn))
    Assert-Check ($pinnedProfile -clike 'com.jpsoftworks.cmdpal.systemcenter.actions.vpn.connect.*' -and
        $pinnedProfile -notlike '*user.pbk*' -and
        $pinnedProfile -ceq $connectId.Invoke($null, @((New-VpnFixture 'USER.PBK' $vpnId))) -and
        $pinnedProfile -cne $connectId.Invoke($null, @((New-VpnFixture 'all-users.pbk' $vpnId))) -and
        $pinnedProfile -cne $connectId.Invoke($null, @((New-VpnFixture 'user.pbk' ([guid]::NewGuid())))) -and
        $connectId.Invoke($null, @((New-VpnFixture 'user.pbk' ([guid]::Empty)))) -ceq '') 'VPN pins distinguish saved profiles and omit phonebook paths and incomplete identities'
    $liveVpn = New-VpnFixture 'user.pbk' $vpnId ([IntPtr]42) ([guid]::NewGuid())
    $replacementVpn = New-VpnFixture 'user.pbk' $vpnId ([IntPtr]42) ([guid]::NewGuid())
    $unidentifiedVpn = New-VpnFixture 'user.pbk' ([guid]::Empty) ([IntPtr]42) ([guid]::NewGuid())
    $createChoice = $vpnPage.GetType().GetMethod('CreateChoice', $flags)
    $liveRow = $createChoice.Invoke($vpnPage, @($liveVpn, 'Connected'))
    $unidentifiedRow = $createChoice.Invoke($vpnPage, @($unidentifiedVpn, 'Connected'))
    Assert-Check ($liveRow.Command.Name -ceq 'Disconnect' -and 'Reconnect' -cin $liveRow.MoreCommands.Title -and
        'Reconnect' -cnotin $unidentifiedRow.MoreCommands.Title) 'Identified VPN sessions offer Reconnect in the Disconnect picker'

    $vpnConnections = $assembly.GetType('JPSoftworks.SystemCenterExtension.VpnConnections')
    $reconnect = $vpnConnections.GetMethod('ReconnectCore', $static)
    $reconnectParameters = $reconnect.GetParameters()
    $replacementId = [guid]::NewGuid()
    $reconnectCases = @(
        @{ Name = 'VPN reconnect dials after disconnecting the selected session'; Active = @($liveVpn)
            Trace = 'profile|sessions|disconnect|sessions|profile|dial'; Message = 'Reconnected to Work VPN.' }
        @{ Name = 'VPN reconnect recovers a session that already dropped'; Active = @()
            Trace = 'profile|sessions|sessions|profile|dial'; Message = 'Reconnected to Work VPN.' }
        @{ Name = 'VPN reconnect preserves a newer session with the same handle'; Active = @($replacementVpn)
            Trace = 'profile|sessions'; Message = 'Already connected to Work VPN.' }
        @{ Name = 'VPN reconnect preserves a session started during disconnect'; Active = @($liveVpn); AfterDisconnect = @($replacementVpn)
            Trace = 'profile|sessions|disconnect|sessions'; Message = 'Already connected to Work VPN.' }
        @{ Name = 'VPN reconnect waits for Windows to release the session'; Active = @($liveVpn); Released = $false
            Trace = 'profile|sessions|disconnect'; Message = 'Windows is still disconnecting Work VPN.*' }
        @{ Name = 'VPN reconnect leaves the session alone when its saved profile was replaced'; Active = @($liveVpn); ProfileId = $replacementId
            Trace = 'profile'; Message = 'The VPN profile or connection changed.*' }
        @{ Name = 'VPN reconnect revalidates the profile before dialing'; Active = @($liveVpn); ProfileAfterDisconnect = $replacementId
            Trace = 'profile|sessions|disconnect|sessions|profile'; Message = 'The VPN profile or connection changed.*' }
    )
    $vpnArrayType = $vpnType.MakeArrayType()
    foreach ($case in $reconnectCases) {
        $reconnectState = @{
            Active = [Management.Automation.LanguagePrimitives]::ConvertTo($case.Active, $vpnArrayType)
            ProfileId = $case.ProfileId ?? $vpnId
            Trace = [Collections.Generic.List[string]]::new()
        }
        $readActive = {
            $reconnectState.Trace.Add('sessions')
            ,$reconnectState.Active
        }
        $readProfile = {
            param($book, $name)
            if ($book -cne $liveVpn.Phonebook -or $name -cne $liveVpn.Name) { throw 'Unexpected VPN profile lookup' }
            $reconnectState.Trace.Add('profile')
            $reconnectState.ProfileId
        }
        $hangUp = {
            param($session)
            if ($session.Handle -ne $liveVpn.Handle -or $session.SessionId -ne $liveVpn.SessionId) { throw 'Unexpected VPN session to disconnect' }
            $reconnectState.Trace.Add('disconnect')
            $reconnectState.Active = [Management.Automation.LanguagePrimitives]::ConvertTo(($case.AfterDisconnect ?? @()), $vpnArrayType)
            $reconnectState.ProfileId = $case.ProfileAfterDisconnect ?? $vpnId
            $case.Released ?? $true
        }
        $dial = {
            param($profile)
            if ($profile.ProfileId -ne $vpnId -or $profile.Phonebook -cne $liveVpn.Phonebook) { throw 'Unexpected VPN profile to dial' }
            $reconnectState.Trace.Add('dial')
            'Reconnected to Work VPN.'
        }
        $arguments = @($liveVpn)
        $argumentIndex = 1
        foreach ($callback in @($readActive, $readProfile, $hangUp, $dial)) {
            $arguments += [Management.Automation.LanguagePrimitives]::ConvertTo($callback, $reconnectParameters[$argumentIndex++].ParameterType)
        }
        $message = $reconnect.Invoke($null, $arguments)
        Assert-Check (($reconnectState.Trace -join '|') -ceq $case.Trace -and $message -clike $case.Message) $case.Name
    }

    $shortcutType = $assembly.GetType('JPSoftworks.SystemCenterExtension.VpnReconnectShortcut')
    $shortcutConstructor = $shortcutType.GetConstructors($flags) | Select-Object -First 1
    $shortcutState = @{ Requests = [Collections.Generic.List[object]]::new(); Notifications = 0; Result = 'Reconnected to Work VPN.' }
    $shortcutReconnect = [Management.Automation.LanguagePrimitives]::ConvertTo({
        param($profile)
        $shortcutState.Requests.Add($profile)
        $shortcutState.Result
    }, $shortcutConstructor.GetParameters()[1].ParameterType)
    $shortcutChanged = [Action]{ $shortcutState.Notifications++ }
    $shortcut = $shortcutConstructor.Invoke(@($shortcutChanged, $shortcutReconnect))
    $shortcutItem = $shortcutType.GetProperty('Item', $flags)
    $observeVpn = $shortcutType.GetMethod('Observe', $flags)
    function Set-VpnShortcutSessions([object[]]$sessions) {
        $snapshot = [Management.Automation.LanguagePrimitives]::ConvertTo($sessions, $vpnArrayType)
        $null = $observeVpn.Invoke($shortcut, (,$snapshot))
    }

    $officeVpn = New-VpnFixture 'all-users.pbk' ([guid]::NewGuid()) ([IntPtr]55) ([guid]::NewGuid()) 'Office VPN' $true
    $travelVpn = New-VpnFixture 'user.pbk' ([guid]::NewGuid()) ([IntPtr]67) ([guid]::NewGuid()) 'Travel VPN'
    Set-VpnShortcutSessions @($liveVpn, $officeVpn)
    Assert-Check (!$shortcutItem.GetValue($shortcut) -and $shortcutState.Notifications -eq 0) 'VPN reconnect shortcut waits for an observed disconnect'
    Set-VpnShortcutSessions @($officeVpn)
    $reconnectItem = $shortcutItem.GetValue($shortcut)
    Assert-Check ($reconnectItem.Title -ceq 'Reconnect VPN' -and $reconnectItem.Subtitle -ceq 'Work VPN' -and
        $reconnectItem.Command.Id -ceq 'com.jpsoftworks.cmdpal.systemcenter.actions.vpn.reconnect' -and
        $shortcutState.Notifications -eq 1 -and $shortcutState.Requests.Count -eq 0) 'A VPN drop advertises a named reconnect command without dialing'
    $workDirectCommand = $reconnectItem.Command
    $reconnectResult = $workDirectCommand.Invoke()
    Assert-Check ($shortcutState.Requests.Count -eq 1 -and $shortcutState.Requests[0].ProfileId -eq $vpnId -and
        $shortcutState.Requests[0].Phonebook -ceq 'user.pbk' -and
        $reconnectResult.Args.Message -clike 'Reconnected to Work VPN*') 'The VPN reconnect shortcut dials the observed saved profile'
    Set-VpnShortcutSessions @($replacementVpn, $officeVpn)
    Assert-Check (!$shortcutItem.GetValue($shortcut) -and $shortcutState.Notifications -eq 2) 'The VPN reconnect shortcut clears after the profile reconnects'

    Set-VpnShortcutSessions @($replacementVpn)
    $staleShortcutResult = $workDirectCommand.Invoke()
    Assert-Check ($shortcutItem.GetValue($shortcut).Subtitle -ceq 'Office VPN' -and $shortcutState.Requests.Count -eq 1 -and
        $staleShortcutResult.Args.Message -clike 'The VPN connection changed*') 'An outdated shortcut cannot reconnect a different VPN'

    Set-VpnShortcutSessions @($officeVpn, $travelVpn)
    Set-VpnShortcutSessions @()
    $multiDropItem = $shortcutItem.GetValue($shortcut)
    Assert-Check ($multiDropItem.Command -is [Microsoft.CommandPalette.Extensions.IListPage] -and
        ($multiDropItem.Command.GetItems().Title -join '|') -ceq 'Office VPN|Travel VPN|Work VPN' -and
        $shortcutState.Requests.Count -eq 1) 'Simultaneous VPN drops appear in the picker alongside an earlier drop without dialing'
    $threeProfilePicker = $multiDropItem.Command
    Set-VpnShortcutSessions @($officeVpn)
    Assert-Check ($multiDropItem.Subtitle -ceq 'Choose from 2 disconnected VPNs' -and [object]::ReferenceEquals($multiDropItem.Command, $threeProfilePicker) -and
        ($threeProfilePicker.GetItems().Title -join '|') -ceq 'Travel VPN|Work VPN') 'The displayed count and the open picker agree when three disconnected VPNs become two'

    $missingProfileReconnect = [Linq.Expressions.Expression]::Lambda(
        $shortcutReconnect.GetType(), [Linq.Expressions.Expression]::Constant($null, [string]),
        [Linq.Expressions.ParameterExpression[]]@([Linq.Expressions.Expression]::Parameter($vpnType, 'profile'))).Compile()
    $shortcut = $shortcutConstructor.Invoke(@($shortcutChanged, $missingProfileReconnect))
    Set-VpnShortcutSessions @($liveVpn, $officeVpn)
    Set-VpnShortcutSessions @()
    $missingProfilePicker = $shortcutItem.GetValue($shortcut).Command
    $resultWithRemovedProfile = ($missingProfilePicker.GetItems() | Where-Object Title -CEQ 'Office VPN').Command.Invoke()
    Assert-Check ($resultWithRemovedProfile.Args.Message -clike 'The VPN profile is no longer available*' -and
        ($missingProfilePicker.GetItems().Title -join '|') -ceq 'Work VPN' -and $shortcutItem.GetValue($shortcut).Subtitle -ceq 'Work VPN') 'Choosing a deleted VPN removes only that profile from the picker'
    $null = $shortcutItem.GetValue($shortcut).Command.Invoke()
    Set-VpnShortcutSessions @()
    Assert-Check (!$shortcutItem.GetValue($shortcut) -and $missingProfilePicker.GetItems().Length -eq 0) 'The reconnect shortcut clears when its last saved profile is gone'

    $shortcut = $shortcutConstructor.Invoke(@($shortcutChanged, $shortcutReconnect))
    $shortcutState.Requests.Clear()
    $sessionOnlyVpn = New-VpnFixture '' ([guid]::Empty) ([IntPtr]70) ([guid]::NewGuid()) 'Session only'
    Set-VpnShortcutSessions @($liveVpn, $replacementVpn, $officeVpn, $sessionOnlyVpn)
    Set-VpnShortcutSessions @($replacementVpn, $officeVpn)
    Assert-Check (!$shortcutItem.GetValue($shortcut)) 'A drop needs a saved profile and its last active VPN session must be gone'
    Set-VpnShortcutSessions @($officeVpn)
    $firstDropItem = $shortcutItem.GetValue($shortcut)
    $firstDirectCommand = $firstDropItem.Command
    $notificationsWhenShown = $shortcutState.Notifications
    $shortcutProperties = [Collections.Generic.List[string]]::new()
    $firstDropItem.add_PropChanged({ param($sender, $change) $shortcutProperties.Add($change.PropertyName) })
    Assert-Check ($firstDropItem.Subtitle -ceq 'Work VPN') 'The retained VPN result initially names the only dropped profile'
    Set-VpnShortcutSessions @()
    $secondDropItem = $shortcutItem.GetValue($shortcut)
    $reconnectPicker = $secondDropItem.Command
    Assert-Check ($secondDropItem.Title -ceq 'Reconnect VPN' -and $reconnectPicker -is [Microsoft.CommandPalette.Extensions.IListPage] -and
        $reconnectPicker.Id -ceq $firstDirectCommand.Id) 'Successive VPN drops keep Reconnect VPN visible with a picker under the same command ID'
    Assert-Check ([object]::ReferenceEquals($firstDropItem, $secondDropItem) -and $firstDropItem.Subtitle -ceq 'Choose from 2 disconnected VPNs' -and
        'Subtitle' -cin $shortcutProperties -and 'Command' -cin $shortcutProperties) 'The displayed VPN result updates its subtitle and switches to the picker after a second drop'
    $reconnectChoices = $reconnectPicker.GetItems()
    $pickerRefreshes = [Collections.Generic.List[int]]::new()
    $reconnectPicker.add_ItemsChanged({ param($sender, $change) $pickerRefreshes.Add($change.TotalItems) })
    Set-VpnShortcutSessions @()
    $staleDirect = $firstDirectCommand.Invoke()
    Assert-Check (($reconnectChoices.Title -join '|') -ceq 'Office VPN|Work VPN' -and
        ($reconnectChoices.Subtitle -join '|') -ceq 'All users|Current user' -and $pickerRefreshes.Count -eq 0 -and
        $shortcutState.Requests.Count -eq 0 -and $staleDirect.Args.Message -clike 'The VPN connection changed*') 'The VPN picker offers each dropped profile once and the old direct action cannot bypass the choice'
    $workChoice = $reconnectChoices | Where-Object Title -CEQ 'Work VPN'
    $null = $workChoice.Command.Invoke()
    Assert-Check ($shortcutState.Requests.Count -eq 1 -and $shortcutState.Requests[0].ProfileId -eq $vpnId -and
        $shortcutState.Requests[0].Phonebook -ceq 'user.pbk') 'Selecting the second VPN in the picker dials only the chosen profile'
    $shortcutProperties.Clear()
    Set-VpnShortcutSessions @($liveVpn)
    $staleChoice = $workChoice.Command.Invoke()
    $remainingVpn = $shortcutItem.GetValue($shortcut)
    Assert-Check ($remainingVpn.Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] -and $remainingVpn.Subtitle -ceq 'Office VPN' -and
        ($reconnectPicker.GetItems().Title -join '|') -ceq 'Office VPN' -and $pickerRefreshes.Count -eq 1 -and
        $shortcutState.Requests.Count -eq 1 -and $staleChoice.Args.Message -clike 'The VPN connection changed*') 'A restored VPN leaves a live picker, rejects its stale row, and restores direct reconnect for the remaining VPN'
    Assert-Check ([object]::ReferenceEquals($secondDropItem, $remainingVpn) -and $secondDropItem.Subtitle -ceq 'Office VPN' -and
        'Subtitle' -cin $shortcutProperties -and 'Command' -cin $shortcutProperties) 'The displayed two-VPN result immediately names the remaining VPN and switches to direct reconnect'
    Assert-Check ($shortcutState.Notifications -eq $notificationsWhenShown) 'A visible VPN result updates without rebuilding the top-level command list'
    $null = $secondDropItem.Command.Invoke()
    Assert-Check ($shortcutState.Requests.Count -eq 2 -and $shortcutState.Requests[1].ProfileId -eq $officeVpn.ProfileId) 'The updated search result dials the VPN named in its subtitle'
    Set-VpnShortcutSessions @($liveVpn, $officeVpn)
    Assert-Check (!$shortcutItem.GetValue($shortcut) -and $shortcutState.Notifications -eq ($notificationsWhenShown + 1) -and $secondDropItem.Subtitle -ceq 'No disconnected VPNs' -and
        $reconnectPicker.GetItems().Length -eq 0 -and $pickerRefreshes.Count -eq 2) 'The command disappears and the open picker clears after both VPNs reconnect'

    $vpnWatcherType = $assembly.GetType('JPSoftworks.SystemCenterExtension.VpnConnectionWatcher')
    $vpnRefreshed = [Threading.ManualResetEventSlim]::new()
    $vpnWatcher = $null
    try {
        $refreshVpn = [Delegate]::CreateDelegate([Action], $vpnRefreshed, $vpnRefreshed.GetType().GetMethod('Set'))
        $registerVpn = [Func[Microsoft.Win32.SafeHandles.SafeWaitHandle,uint32]] { [uint32]0 }
        $constructor = $vpnWatcherType.GetConstructors($flags) | Select-Object -First 1
        $vpnWatcher = $constructor.Invoke(@($refreshVpn, $registerVpn))
        $vpnNotification = $vpnWatcherType.GetField('_notification', $flags).GetValue($vpnWatcher)
        $null = $vpnNotification.Set()
        Assert-Check ($vpnRefreshed.Wait(5000)) 'A RAS notification requests a VPN refresh'
        $vpnRefreshed.Reset()
        $null = $vpnNotification.Set()
        Assert-Check ($vpnRefreshed.Wait(5000)) 'The VPN watcher keeps listening after a refresh'
    } finally {
        if ($vpnWatcher) { $vpnWatcher.Dispose() }
        $vpnRefreshed.Dispose()
    }

    $readVpn = $assembly.GetType('JPSoftworks.SystemCenterExtension.VpnConnections').GetMethod('GetVpnProfileId', $static)
    [string]$testBook = [IO.Path]::Combine([IO.Path]::GetTempPath(), ('cmdpal-vpn-' + [guid]::NewGuid() + '.pbk'))
    try {
        [IO.File]::WriteAllLines($testBook, @(
            '[Fixture VPN]','Encoding=1','PBVersion=8','Type=2','Guid=1312824438DC2345852BB29FE1D66B31','',
            'MEDIA=rastapi','Port=VS2-0','Device=WAN Miniport (IKEv2)','','DEVICE=vpn','PhoneNumber=192.0.2.1','',
            '[Fixture modem]','Encoding=1','PBVersion=8','Type=1','','MEDIA=rastapi','Port=COM1',
            'Device=Standard Modem','','DEVICE=modem','PhoneNumber=5550100',''
        ), [Text.Encoding]::ASCII)
        Assert-Check ($readVpn.Invoke($null,@($testBook,'Fixture VPN')) -eq [guid]'44821213-dc38-4523-852b-b29fe1d66b31' -and
            $null -eq $readVpn.Invoke($null,@($testBook,'Fixture modem'))) 'Windows RAS reads the VPN profile ID and excludes dial-up entries'
    } finally { [IO.File]::Delete($testBook) }
    $netBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.network')
    $netActions = $netBand.Command.GetItems()[0].MoreCommands.Title
    Assert-Check ('Internet speed test' -in $netActions -and 'Copy local IP address' -in $netActions) 'Network dock offers IP copy and browser test'
    Assert-Check ('Local IP address' -in $networkRows.Title -and 'Internet speed test' -in $networkRows.Title) 'Network offers local IP and a browser speed test'
    $publicIpHome = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.copy.public.ip')
    $publicIpNetwork = $networkRows | Where-Object Title -ceq 'Public IP address'
    $publicIpDock = $networkDock.MoreCommands | Where-Object Title -ceq 'Copy public IP address'
    $publicIpDockSettings = $networkDock.MoreCommands | Where-Object Title -ceq 'Public IP lookup settings'
    $publicIpHomeSettings = $publicIpHome.MoreCommands | Where-Object Title -ceq 'Public IP lookup settings'
    Assert-Check ([object]::ReferenceEquals($publicIpHome.Command, $publicIpNetwork.Command) -and
        [object]::ReferenceEquals($publicIpHome.Command, $publicIpDock.Command) -and
        [object]::ReferenceEquals($publicIpHomeSettings.Command, $publicIpDockSettings.Command)) 'Public IP copy and settings are shared across entry points'
    $publicIpBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.public.ip')
    $publicIpDockItem = $publicIpBand.Command.GetItems()[0]
    Assert-Check ($publicIpBand.Title -ceq 'System Center - Public IP' -and $publicIpDockItem.Icon.Dark.Icon -ceq [string][char]0xE774 -and
        [object]::ReferenceEquals($publicIpDockItem, $provider.GetCommandItem($publicIpDockItem.Command.Id)) -and
        ($publicIpDockItem.MoreCommands.Title -join '|') -ceq 'Refresh public IP address|Copy public IPv6 address|Public IP lookup settings' -and
        $publicIpDockItem.MoreCommands[0].Icon.Dark.Icon -ceq [string][char]0xE72C) 'Public IP band restores its globe, manual refresh glyph, IPv6 copy, and settings'
    $publicIpMenu = $publicIpDockItem.MoreCommands.Title -join '|'
    Assert-Check (($publicIpHome.MoreCommands.Title -join '|') -ceq $publicIpMenu -and
        ($publicIpNetwork.MoreCommands.Title -join '|') -ceq $publicIpMenu) 'Home and Network expose the same Public IP actions as the dock'
    $localIpHome = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.copy.local.ip')
    $localIpNetwork = $networkRows | Where-Object Title -ceq 'Local IP address'
    $localIpBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.local.ip')
    $localIpDockItem = $localIpBand.Command.GetItems()[0]
    Assert-Check ($localIpDockItem.Command.Name -ceq 'Copy local IP address' -and
        $publicIpDockItem.Command.Name -ceq 'Copy public IP address') 'IP dock buttons use explicit copy command names'
    foreach ($pair in @(@($localIpHome, $localIpNetwork, $localIpBand), @($publicIpHome, $publicIpNetwork, $publicIpBand))) {
        Assert-Check ($pair[0].Command.Id -ceq $pair[1].Command.Id -and
            $pair[0].GetProperties()[$dockPinTarget] -ceq $pair[2].Command.Id -and
            $pair[1].GetProperties()[$dockPinTarget] -ceq $pair[2].Command.Id) "Home and Network pin $($pair[2].Title) by band ID"
    }
    Assert-Check ($localIpDockItem.Icon.Dark.Icon -ceq [string][char]0xEDA3 -and
        [object]::ReferenceEquals($localIpDockItem, $provider.GetCommandItem($localIpDockItem.Command.Id)) -and
        ($localIpDockItem.MoreCommands.Title -join '|') -ceq 'Refresh local IP address|Copy local IPv6 address|Choose adapter...' -and
        $localIpDockItem.MoreCommands[2].Command.PSObject.Methods['GetItems']) 'Local IP band restores its network icon, refresh, IPv6 copy, and adapter picker'
    Assert-Check (($localIpHome.MoreCommands.Title -join '|') -ceq ($localIpDockItem.MoreCommands.Title -join '|')) 'Home Local IP exposes the same actions as the dock'

    $localIpProbe = [JPSoftworks.SystemCenterExtension.SystemCenterExtensionCommandsProvider]::new()
    try {
        $networkFeature = $localIpProbe.GetType().GetField('_network',$flags).GetValue($localIpProbe)
        $networkFeatureType = $networkFeature.GetType()
        $updateLocalIpDock = $networkFeatureType.GetMethod('UpdateLocalIpDock', $flags)
        $localDockProbe = $networkFeatureType.GetField('_dockLocalIpItem', $flags).GetValue($networkFeature)
        foreach ($address in '192.0.2.1', '2001:db8::1', $null) {
            $updateLocalIpDock.Invoke($networkFeature, @($address))
            Assert-Check ($localDockProbe.Title -ceq ($address ?? 'Local IP')) "Local dock shows the compact title $($address ?? 'Local IP')"
        }
        $updateLocalIpDock.Invoke($networkFeature, @('192.0.2.99'))
        $localRefresh = $localDockProbe.MoreCommands[0].Command.Invoke()
        Assert-Check ($localRefresh.Kind -eq 'ShowToast' -and $localDockProbe.Title -cne '192.0.2.99') 'Manual local IP refresh updates the dock from Windows'
    } finally { $localIpProbe.Dispose() }

    $publicIpType = $assembly.GetType('JPSoftworks.SystemCenterExtension.PublicIpAddressCommands')
    $publicIpPath = 'Software\SystemCenterExtension.Smoke.PublicIp.' + [guid]::NewGuid().ToString('N')
    $makePublicIp = $publicIpType.GetConstructor($flags, $null, @($service.GetType(), [string]), $null)
    $makePublicIpCopyItem = $publicIpType.GetMethod('CreateCopyItem', $flags)
    $readPublicIpSettings = $publicIpType.GetMethod('ReadSettings', $flags)
    $getPublicIpDockItem = $publicIpType.GetProperty('DockItem', $flags)
    $publicIpFixture = $null
    $freshPublicIp = $null
    try {
        $publicIpFixture = $makePublicIp.Invoke(@($service, $publicIpPath))
        $publicIpCopyItem = $makePublicIpCopyItem.Invoke($publicIpFixture, @($false))
        Assert-Check ($publicIpCopyItem.Title -ceq 'Public IP address' -and $publicIpCopyItem.Command.Name -ceq 'Copy public IP address' -and
            $getPublicIpDockItem.GetValue($publicIpFixture).Title -ceq 'Public IP') 'Public IP row and empty dock tile use status titles'
        $publicIpSetup = $publicIpCopyItem.Command.Invoke()
        $ipv4Providers = $publicIpSetup.Args.PrimaryCommand.GetItems()
        Assert-Check ($publicIpSetup.Kind -eq 'Confirm' -and $publicIpSetup.Args.Description -like '*will see your public IP address*' -and
            ($ipv4Providers.Title -join '|') -ceq 'ipify|Cloudflare (icanhazip)' -and
            ($ipv4Providers.Subtitle -join '|') -ceq 'api.ipify.org|ipv4.icanhazip.com' -and
            $null -eq $readPublicIpSettings.Invoke($publicIpFixture, @()).Item1) 'Public IPv4 copy asks for consent and shows the IPv4 endpoints'
        $refreshPublicIp = $getPublicIpDockItem.GetValue($publicIpFixture).MoreCommands[0].Command.Invoke()
        Assert-Check ($refreshPublicIp.Kind -eq 'Confirm' -and $refreshPublicIp.Args.PrimaryCommand.GetItems()[0].Command.Name -ceq 'Allow and refresh') 'On-demand dock refresh asks for consent before its first request'
        $copyPublicIpv6 = $getPublicIpDockItem.GetValue($publicIpFixture).MoreCommands[1].Command.Invoke()
        $ipv6Providers = $copyPublicIpv6.Args.PrimaryCommand.GetItems()
        Assert-Check ($copyPublicIpv6.Kind -eq 'Confirm' -and !$readPublicIpSettings.Invoke($publicIpFixture, @()).Item1 -and
            ($ipv6Providers.Subtitle -join '|') -ceq 'api6.ipify.org|ipv6.icanhazip.com' -and
            $ipv6Providers[0].Command.Name -ceq 'Allow and copy IPv6 address') 'Public IPv6 copy requires first-use consent and shows the IPv6 endpoints'

        $publicIpSettings = ($publicIpCopyItem.MoreCommands | Where-Object Title -ceq 'Public IP lookup settings').Command
        foreach ($choice in @(@('ipify', 'ipify'), @('Cloudflare (icanhazip)', 'icanhazip'))) {
            $publicIpChoice = $publicIpSettings.GetItems() | Where-Object Title -ceq $choice[0]
            $before = $readPublicIpSettings.Invoke($publicIpFixture, @())
            $allow = $publicIpChoice.Command.Invoke()
            Assert-Check ($allow.Kind -eq 'Confirm' -and $allow.Args.Description -like "*$($publicIpChoice.Subtitle)*" -and
                [object]::Equals($before, $readPublicIpSettings.Invoke($publicIpFixture, @()))) "Selecting $($choice[0]) requires confirmation"
            $null = $allow.Args.PrimaryCommand.Invoke()
            $saved = $readPublicIpSettings.Invoke($publicIpFixture, @())
            Assert-Check ($saved.Item1.Id -ceq $choice[1] -and !$saved.Item2) "Confirmed $($choice[0]) persists for on-demand lookup only"
        }

        $lookups = $publicIpType.GetField('_lookups', $flags).GetValue($publicIpFixture)
        $lookupKeyType = $lookups.GetType().GetGenericArguments()[0]
        $normalKey = [Activator]::CreateInstance($lookupKeyType, @($saved.Item1, $false))
        $v6Key = [Activator]::CreateInstance($lookupKeyType, @($saved.Item1, $true))
        $lookups.Add($normalKey, [Threading.Tasks.Task]::FromResult[string]('192.0.2.17'))
        $lookups.Add($v6Key, [Threading.Tasks.Task]::FromResult[string]('2001:db8::17'))
        $null = $getPublicIpDockItem.GetValue($publicIpFixture).MoreCommands[0].Command.Invoke()
        Assert-Check ($getPublicIpDockItem.GetValue($publicIpFixture).Title -ceq '192.0.2.17' -and
            $lookups.ContainsKey($v6Key)) 'Manual refresh consumes a pending public IP lookup independently of IPv6'
        $lookupMethod = $publicIpType.GetMethod('LookupAddress', $flags)
        $lookups.Add($normalKey, [Threading.Tasks.Task]::FromException[string]([TimeoutException]::new()))
        $copyAction = [Enum]::Parse($lookupMethod.GetParameters()[1].ParameterType, 'Copy')
        $copyResult = $lookupMethod.Invoke($publicIpFixture, @($saved.Item1, $copyAction, $false))
        Assert-Check ($copyResult -like '*could not provide a public IP address*' -and !$lookups.ContainsKey($normalKey)) 'Manual copy reports the shared lookup result when a refresh is already pending'

        $start = $publicIpSettings.GetItems() | Where-Object Title -ceq 'Enable automatic refresh'
        Assert-Check ([IO.Path]::GetFileName($start.Icon.Light.Icon) -ceq 'PublicIpRefresh-Unchecked-Light.svg' -and
            [IO.Path]::GetFileName($start.Icon.Dark.Icon) -ceq 'PublicIpRefresh-Unchecked-Dark.svg') 'Automatic public IP refresh shows unchecked icons for on-demand lookup'
        $allowAutomatic = $start.Command.Invoke()
        Assert-Check ($allowAutomatic.Kind -eq 'Confirm' -and $allowAutomatic.Args.Description -like '*icanhazip.com*every 15 minutes*unpinned*' -and
            !$readPublicIpSettings.Invoke($publicIpFixture, @()).Item2) 'Automatic public IP refresh requires separate consent even with a provider already selected'
        $null = $allowAutomatic.Args.PrimaryCommand.Invoke()
        $freshPublicIp = $makePublicIp.Invoke(@($service, $publicIpPath))
        $saved = $readPublicIpSettings.Invoke($freshPublicIp, @())
        Assert-Check ($saved.Item1.Id -ceq 'icanhazip' -and $saved.Item2) 'Automatic refresh survives a new System Center instance'

        $stop = $publicIpSettings.GetItems() | Where-Object Title -ceq 'Turn off automatic refresh'
        Assert-Check ([IO.Path]::GetFileName($stop.Icon.Light.Icon) -ceq 'PublicIpRefresh-Checked-Light.svg' -and
            [IO.Path]::GetFileName($stop.Icon.Dark.Icon) -ceq 'PublicIpRefresh-Checked-Dark.svg') 'Automatic public IP refresh shows checked icons after consent'
        $null = $stop.Command.Invoke()
        $saved = $readPublicIpSettings.Invoke($freshPublicIp, @())
        $restart = $publicIpSettings.GetItems() | Where-Object Title -ceq 'Enable automatic refresh'
        Assert-Check ($saved.Item1.Id -ceq 'icanhazip' -and !$saved.Item2 -and
            $restart.Icon.Light.Icon -ceq $start.Icon.Light.Icon -and
            $restart.Icon.Dark.Icon -ceq $start.Icon.Dark.Icon) 'Stopping automatic refresh restores unchecked icons and preserves on-demand permission'

        $disablePublicIp = $publicIpSettings.GetItems() | Where-Object Title -ceq 'Disable public IP lookup'
        $null = $disablePublicIp.Command.Invoke()
        Assert-Check ($publicIpCopyItem.Command.Invoke().Kind -eq 'Confirm' -and
            $null -eq $readPublicIpSettings.Invoke($publicIpFixture, @()).Item1) 'Disabling public IP lookup restores the consent prompt'

        $publicIpKey = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($publicIpPath)
        try { $publicIpKey.SetValue('Provider', 'automatic:unknown') } finally { $publicIpKey.Dispose() }
        Assert-Check ($publicIpCopyItem.Command.Invoke().Kind -eq 'Confirm' -and !$readPublicIpSettings.Invoke($publicIpFixture, @()).Item2) 'An unknown provider ID cannot enable automatic refresh'
    } finally {
        if ($publicIpFixture) { $publicIpFixture.Dispose() }
        if ($freshPublicIp) { $freshPublicIp.Dispose() }
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($publicIpPath, $false)
    }

    $parsePublicIp = $assembly.GetType('JPSoftworks.SystemCenterExtension.PublicIpAddressProvider').GetMethod('ParseAddress', $static)
    Assert-Check ($parsePublicIp.Invoke($null, @(" 192.0.2.1`r`n", $false)) -ceq '192.0.2.1' -and
        $null -eq $parsePublicIp.Invoke($null, @('2001:db8::1', $false)) -and
        $null -eq $parsePublicIp.Invoke($null, @('127.1', $false)) -and
        $null -eq $parsePublicIp.Invoke($null, @('<html>error</html>', $false))) 'Public IPv4 lookup accepts canonical IPv4 and rejects IPv6 or malformed responses'
    Assert-Check ($parsePublicIp.Invoke($null, @("2001:DB8::1`n", $true)) -ceq '2001:db8::1' -and
        $null -eq $parsePublicIp.Invoke($null, @('192.0.2.1', $true)) -and
        $null -eq $parsePublicIp.Invoke($null, @('::ffff:192.0.2.1', $true)) -and
        $null -eq $parsePublicIp.Invoke($null, @('fe80::1%12', $true))) 'Public IPv6 copy accepts IPv6 and rejects IPv4 or scoped responses'
    $adapters = @($service.GetActiveNetworkAdapters())
    $current = $adapters | Where-Object IsInternetConnection | Select-Object -First 1
    if (!$current -and $adapters.Count -eq 1) { $current = $adapters[0] }
    if ($current.LocalAddress) {
        $ipRow = $networkRows | Where-Object Title -eq 'Local IP address'
        Assert-Check ($ipRow.Subtitle.Contains($current.LocalAddress) -and $ipRow.Command.Name -ceq 'Copy IP address') 'Displayed address is copyable and belongs to the current adapter'
    }
    $adapterType = $assembly.GetType('JPSoftworks.SystemCenterExtension.ActiveNetworkAdapterSnapshot')
    function New-TestAdapter([string[]] $v4, [string[]] $v6) {
        $testAdapter = [Activator]::CreateInstance($adapterType,
            @('test', 'Test adapter', $false, $false, [long]1000000000, 'Ethernet', $null,
              $v4, $v6, [string[]]@(), [string[]]@()))
        return $testAdapter
    }
    Assert-Check ((New-TestAdapter @('169.254.1.1', '192.0.2.1') @('2001:db8::1')).LocalAddress -eq '192.0.2.1') 'Usable IPv4 takes precedence over link-local IPv4'
    Assert-Check ((New-TestAdapter @('169.254.1.1') @('fe80::1%12', '2001:db8::1')).LocalAddress -eq '2001:db8::1') 'Routable IPv6 takes precedence over link-local addresses'
    Assert-Check ((New-TestAdapter @() @('fe80::1%12')).LocalAddress -eq 'fe80::1%12') 'IPv6-only local links retain their scoped address'
    $dualStack = New-TestAdapter @('192.0.2.1') @('fe80::1%12', '2001:db8::1')
    Assert-Check ($dualStack.LocalAddress -ceq '192.0.2.1' -and $dualStack.LocalIpv6Address -ceq '2001:db8::1' -and
        (New-TestAdapter @('192.0.2.1') @('fe80::1%12')).LocalIpv6Address -ceq 'fe80::1%12') 'Local IPv6 copy prefers non-link-local IPv6 and keeps scope when needed'
    $single = [Array]::CreateInstance($adapterType, 1)
    $single[0] = New-TestAdapter @('192.0.2.1') @()
    $localStatus = $service.GetType().GetMethod('GetLocalNetworkStatus', $static)
    $local = $localStatus.Invoke($null, @($false, $single))
    Assert-Check ($local.IsConnected -and $local.Summary.Contains('Local connection') -and $local.LocalAddress -eq '192.0.2.1') 'Dock shows the sole LAN address without a preferred internet profile'
    $multiple = [Array]::CreateInstance($adapterType, 2)
    $multiple[0] = $single[0]
    $multiple[1] = New-TestAdapter @('192.0.2.2') @()
    $ambiguous = $localStatus.Invoke($null, @($false, $multiple))
    Assert-Check ($ambiguous.IsConnected -and !$ambiguous.LocalAddress) 'Multiple local links keep address selection explicit'
    $networkPage = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.network').Command
    $copyAddress = $networkPage.GetType().GetMethods($flags) | Where-Object { $_.Name -ceq 'CopyLocalAddress' -and $_.GetParameters().Length -eq 2 }
    $choose = $copyAddress.Invoke($networkPage,@($multiple, $false))
    Assert-Check ($choose.Kind -eq 'Confirm' -and $choose.Args.PrimaryCommand.Name -ceq 'Choose adapter' -and
        $choose.Args.PrimaryCommand.PSObject.Methods['GetItems']) 'Copy local IP offers an adapter picker for ambiguous connections'
    $emptyAdapters = [Array]::CreateInstance($adapterType,0)
    $noAddress = $copyAddress.Invoke($networkPage,@($emptyAdapters, $false))
    Assert-Check ($noAddress.Kind -eq 'ShowToast' -and $noAddress.Args.Message -like 'No active network adapter*') 'Copy local IP explains an unavailable address'
    $noIpv6 = $copyAddress.Invoke($networkPage,@($single, $true))
    $multiple[1] = $dualStack
    $chooseIpv6 = $copyAddress.Invoke($networkPage,@($multiple, $true))
    Assert-Check ($noIpv6.Kind -eq 'ShowToast' -and $noIpv6.Args.Message -like '*IPv6*' -and $chooseIpv6.Kind -eq 'Confirm' -and
        $chooseIpv6.Args.PrimaryCommand.Title -ceq 'Copy local IPv6 address') 'Local IPv6 copy reports IPv4-only connections and offers an IPv6 adapter picker when needed'
    $network = $service.GetNetworkStatus()
    if ($current.IsInternetConnection -and $network.IsConnected -and $current.LocalAddress) {
        Assert-Check ($network.Summary.Contains($current.LocalAddress)) 'Network home and dock summary show the current adapter IP'
    }
    if ($current.LinkSpeedText) {
        Assert-Check (($networkRows | Where-Object Title -eq 'Adapter link speed').Subtitle.Contains($current.LinkSpeedText)) 'Adapter link speed is visible on the Network page'
    }

    $modes = $service.GetType().GetMethod('GetPowerModes', $static)
    $performance = [guid]'8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c'
    $saver = [guid]'a1841308-3541-4fab-bc81-f71556f20b4a'
    Assert-Check ($modes.Invoke($null, @($performance, $true)).Count -eq 0 -and
        $modes.Invoke($null, @($saver, $false)).Count -eq 0) 'High performance and Power saver fall back to plan selection'
    $power = $service.GetPowerStatus()
    $powerRows = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.power').Command.GetItems()
    $modePicker = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.power.mode')
    $modeRows = $modePicker.Command.GetItems()
    $nestedModes = @($powerRows | Where-Object { $_.Section -ceq 'Power Modes' -and $_.Command })
    Assert-Check ($modeRows.Count -ge 1 -and !(Compare-Object @($nestedModes.Title) @($modeRows.Title)) -and
        $modePicker.Subtitle) 'Saved power mode picker still opens the current source choices or their unavailable state'
    $powerPage = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.power').Command
    $powerFixture = [Activator]::CreateInstance($powerPage.GetType(),@($service,$null))
    $powerUpdate = $powerFixture.GetType().GetMethod('UpdateStatus',$flags)
    $powerType = $power.GetType()
    $syntheticModeType = $assembly.GetType('JPSoftworks.SystemCenterExtension.PowerModeSnapshot')
    $syntheticModes = [Array]::CreateInstance($syntheticModeType,2)
    $syntheticModes[0] = [Activator]::CreateInstance($syntheticModeType,@('fixture-balanced','Balanced',$true))
    $syntheticModes[1] = [Activator]::CreateInstance($syntheticModeType,@('fixture-efficient','Efficient',$false))
    $batteryBefore = [Activator]::CreateInstance($powerType,@($true,$false,$false,70,$false,$power.ActivePlanName,
        $power.AvailablePlans,'Balanced',$syntheticModes))
    $getPowerActions = $powerFixture.GetType().GetMethod('GetDockActions',$flags)
    $dockPowerState = $powerType.GetMethod('<Clone>$').Invoke($batteryBefore,@())
    $dockPowerState.CanToggleEnergySaver = $true
    $batteryActions = $getPowerActions.Invoke($powerFixture,@($dockPowerState))
    $expectedBatterySettings = $modernPower ? $powerSettingsTitle : "$powerSettingsTitle|Battery saver settings"
    $saverLabel = $saverFeature.ToLowerInvariant()
    Assert-Check (($batteryActions.Title -join '|') -ceq "$expectedBatterySettings||Show battery health|Set power mode...|Turn $saverLabel on" -and
        $batteryActions[-2].Command.Id -ceq $modePicker.Command.Id -and $batteryActions[-1].Command.Name -ceq 'Turn on') 'Battery dock groups platform settings, health, power modes and the available saver switch'
    $dockPowerState.IsBatterySaverOn = $true
    $batteryActions = $getPowerActions.Invoke($powerFixture,@($dockPowerState))
    Assert-Check ($batteryActions[-1].Title -ceq "Turn $saverLabel off" -and
        ('Set power mode...' -cin $batteryActions.Title) -eq ($saverFeature -cne 'Energy saver')) 'Power dock follows saver direction and hides locked modes'
    $dockPowerState.HasBattery = $false
    $dockPowerState.CanToggleEnergySaver = $false
    $dockPowerState.AvailableModes = [Array]::CreateInstance($syntheticModeType,0)
    $desktopActions = $getPowerActions.Invoke($powerFixture,@($dockPowerState))
    Assert-Check (($desktopActions.Title -join '|') -ceq $powerSettingsTitle) 'A desktop without adjustable modes or saver keeps just power settings'
    $batteryAfter = [Activator]::CreateInstance($powerType,@($true,$false,$false,64,$false,$power.ActivePlanName,
        $power.AvailablePlans,'Balanced',$syntheticModes))
    $batteryUnknown = [Activator]::CreateInstance($powerType,@($true,$false,$false,$null,$false,$power.ActivePlanName,
        $power.AvailablePlans,'Balanced',$syntheticModes))
    $powerType.GetProperty('EstimatedBatteryTimeRemaining').SetValue($batteryAfter,[TimeSpan]::FromMinutes(135))
    $powerFixture.GetType().GetField('_power',$flags).SetValue($powerFixture,$batteryBefore)
    $powerFixture.GetType().GetField('_modePower',$flags).SetValue($powerFixture,$batteryBefore)
    $null = $powerUpdate.Invoke($powerFixture,@($batteryBefore))
    $powerOverview = $powerFixture.GetType().GetField('_overviewItems',$flags).GetValue($powerFixture)
    $powerModeItems = $powerFixture.GetType().GetField('_modeItems',$flags).GetValue($powerFixture)
    $liveItemsProperty = $powerOverview.GetType().GetProperty('Items',$flags)
    $activePlanRow = $liveItemsProperty.GetValue($powerOverview) | Where-Object Title -ceq 'Active power plan'
    $modeRow = $liveItemsProperty.GetValue($powerModeItems) | Where-Object Title -ceq 'Efficient'
    $modeCommand = $modeRow.Command
    $batteryRow = $powerFixture.GetType().GetField('_batteryItem',$flags).GetValue($powerFixture)
    $batteryListChange = [Threading.ManualResetEventSlim]::new()
    $powerChangeEvent = $powerFixture.GetType().GetEvent('ItemsChanged')
    $powerChangeSignal = [Linq.Expressions.Expression]::Call([Linq.Expressions.Expression]::Constant($batteryListChange),
        $batteryListChange.GetType().GetMethod('Set'))
    $powerChangeHandler = [Linq.Expressions.Expression]::Lambda($powerChangeEvent.EventHandlerType,$powerChangeSignal,
        [Linq.Expressions.ParameterExpression[]]$listParameters).Compile()
    $modePage = $powerFixture.GetType().GetProperty('Modes',$flags).GetValue($powerFixture)
    $powerChangeEvent.AddEventHandler($powerFixture,$powerChangeHandler)
    $modeChangeEvent = $modePage.GetType().GetEvent('ItemsChanged')
    $modeChangeEvent.AddEventHandler($modePage,$powerChangeHandler)
    try {
        $null = $powerUpdate.Invoke($powerFixture,@($batteryAfter))
        Assert-Check (!$batteryListChange.IsSet -and $batteryRow.Subtitle -ceq '64% - On battery - About 2 h 15 min remaining' -and
            $batteryRow.Tags.Count -eq 1 -and $batteryRow.Tags[0].Text -cmatch '^(?:\u25FC\uFE0E){6}(?:\u25FB\uFE0E){4}$') 'Battery charge and runtime update in place'
        $null = $powerUpdate.Invoke($powerFixture,@($batteryBefore))
        Assert-Check (!$batteryListChange.IsSet -and $batteryRow.Subtitle -ceq '70% - On battery' -and
            $batteryRow.Tags.Count -eq 1 -and $batteryRow.Tags[0].Text -cmatch '^(?:\u25FC\uFE0E){7}(?:\u25FB\uFE0E){3}$') 'Battery runtime clears when the estimate becomes unavailable'
        $null = $powerUpdate.Invoke($powerFixture,@($batteryUnknown))
        Assert-Check (!$batteryListChange.IsSet -and $batteryRow.Subtitle -ceq 'On battery' -and
            $batteryRow.Tags.Count -eq 0) 'Battery overview clears the meter in place when charge is unavailable'
        $linkedBatteryRow = $powerPage.GetItems() | Where-Object Title -ceq 'Battery'
        Assert-Check ([object]::ReferenceEquals($linkedBatteryRow.Command,$batteryPage) -and
            $linkedBatteryRow.Command.Title -ceq 'Battery details') 'Battery row opens the same details page as Show battery health'
        $selectedModes = $syntheticModes.Clone()
        $selectedModes[0] = [Activator]::CreateInstance($syntheticModeType,@('fixture-balanced','Balanced',$false))
        $selectedModes[1] = [Activator]::CreateInstance($syntheticModeType,@('fixture-efficient','Efficient',$true))
        $changedPower = [Activator]::CreateInstance($powerType,@($true,$false,$false,69,$false,'Different active plan',
            $power.AvailablePlans,'Efficient',$selectedModes))
        $null = $powerUpdate.Invoke($powerFixture,@($changedPower))
        Assert-Check (!$batteryListChange.IsSet -and $activePlanRow.Subtitle -ceq 'Different active plan' -and
            $modeRow.Subtitle -ceq 'Current - On battery' -and $modeRow.Title -ceq 'Efficient' -and
            $modeCommand.Name -ceq 'Set mode' -and [object]::ReferenceEquals($modeCommand,$modeRow.Command)) 'Power mode and active plan changes update existing rows'
        $noModes = [Array]::CreateInstance($syntheticModeType,0)
        $unavailableModes = [Activator]::CreateInstance($powerType,@($true,$false,$false,69,$false,'Different active plan',
            $power.AvailablePlans,'',$noModes))
        $null = $powerUpdate.Invoke($powerFixture,@($unavailableModes))
        Assert-Check $batteryListChange.IsSet 'Removing power modes requests a list refresh'
    } finally {
        $modeChangeEvent.RemoveEventHandler($modePage,$powerChangeHandler)
        $powerChangeEvent.RemoveEventHandler($powerFixture,$powerChangeHandler)
        $batteryListChange.Dispose()
    }
    $modeCommands = $powerPage.GetType().GetMethod('HomeCommands',$flags)
    $expectedModes = @($modeRows | Where-Object { $_.Command.Name -ceq 'Set mode' } | ForEach-Object { "Set power mode - $($_.Title)" })
    $liveModes = @($powerProvider.TopLevelCommands() | Where-Object { $_.Command.Id -like 'com.jpsoftworks.cmdpal.systemcenter.actions.power.mode.*' })
    Assert-Check (!(Compare-Object $expectedModes @($liveModes | ForEach-Object Title))) 'Home exposes the power modes available for this source'
    foreach ($row in $liveModes) {
        Assert-Check ($row.Command.PSObject.Methods['Invoke'] -and $provider.GetCommandItem($row.Command.Id).Title -ceq $row.Title) "Restore $($row.Title)"
    }
    $fixturePower = $power.GetType().GetMethod('<Clone>$').Invoke($power,@())
    $knownModes = $assembly.GetType('JPSoftworks.SystemCenterExtension.NativeMethods').GetMethod('GetKnownPowerModes',$static)
    $fixturePower.AvailableModes = $knownModes.Invoke($null,@([guid]::Empty))
    $fixturePower.IsPluggedIn = $true
    $fixturePower.IsBatterySaverOn = $false
    $acModes = $modeCommands.Invoke($powerPage,@($fixturePower))
    $fixturePower.IsPluggedIn = $false
    $dcModes = $modeCommands.Invoke($powerPage,@($fixturePower))
    $balanced = $acModes | Where-Object Title -ceq 'Set power mode - Balanced'
    Assert-Check ($acModes.Count -eq 3 -and $balanced.Subtitle -ceq 'Current - Plugged in' -and
        ($dcModes | Where-Object Title -ceq $balanced.Title).Subtitle -ceq 'Current - On battery' -and
        !(Compare-Object $acModes.Command.Id $dcModes.Command.Id) -and ($acModes.Command.Id | Sort-Object -Unique).Count -eq 3) 'Direct power commands retain mode IDs across AC and battery and identify the current mode'
    $fixturePower.IsPluggedIn = $null
    Assert-Check ($modeCommands.Invoke($powerPage,@($fixturePower)).Count -eq 0) 'Home hides power commands when the power source is unknown'
    $batteryIcon = $assembly.GetType('JPSoftworks.SystemCenterExtension.Icons').GetMethod('Battery', $static)
    function Get-TestBatteryIcon($pluggedIn, $charging, $percent, $saverOn, $hasBattery = $true) {
        $snapshot = $power.GetType().GetMethod('<Clone>$').Invoke($power, @())
        $snapshot.IsPluggedIn = $pluggedIn
        $snapshot.IsCharging = $charging
        $snapshot.BatteryPercent = $percent
        $snapshot.IsBatterySaverOn = $saverOn
        $snapshot.HasBattery = $hasBattery
        return $batteryIcon.Invoke($null, @($snapshot)).Dark.Icon
    }

    $deviceBatteryIcon = $assembly.GetType('JPSoftworks.SystemCenterExtension.Icons').GetMethod('BatteryLevel', $static)
    foreach ($level in 0..10) {
        $percent = $level * 10
        $normal = [string][char](0xEBA0 + $level)
        Assert-Check ((Get-TestBatteryIcon $false $false $percent $false) -ceq $normal -and
            $deviceBatteryIcon.Invoke($null,@($percent)).Dark.Icon -ceq $normal) "System and Bluetooth batteries use MobBattery$level"
        Assert-Check ((Get-TestBatteryIcon $true $false $percent $false) -ceq [string][char](0xEBAB + $level)) "External power uses MobBatteryCharging$level"
        Assert-Check ((Get-TestBatteryIcon $false $false $percent $true) -ceq [string][char](0xEBB6 + $level)) "Energy saver on battery uses MobBatterySaver$level"
    }
    $plugged = Get-TestBatteryIcon $true $false 97 $false
    Assert-Check ($plugged -ceq [string][char]0xEBB4 -and
        (Get-TestBatteryIcon $true $false 97 $true) -ceq $plugged -and
        (Get-TestBatteryIcon $null $true 97 $false) -ceq $plugged) 'External power takes precedence over saver and uses the reported charge level'
    Assert-Check ((Get-TestBatteryIcon $false $false 99 $false) -ceq [string][char]0xEBA9 -and
        (Get-TestBatteryIcon $false $false 101 $false) -ceq [string][char]0xEBAA -and
        (Get-TestBatteryIcon $false $false -1 $false) -ceq [string][char]0xEBA0) 'Battery levels stay within their glyph range and reach full at 100 percent'
    Assert-Check ((Get-TestBatteryIcon $true $false $null $false) -ceq [string][char]0xE945 -and
        (Get-TestBatteryIcon $true $false $null $false $null) -ceq [string][char]0xE945 -and
        (Get-TestBatteryIcon $true $false $null $false $false) -ceq [string][char]0xE7E8 -and
        (Get-TestBatteryIcon $null $false $null $false $null) -ceq [string][char]0xEC02) 'Missing readings distinguish external power, batteryless PCs and unknown status'

    $powerBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.power')
    $powerPage = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.power').Command
    $homeSaver = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.actions.power.saver.settings')
    $modernSaver = $saverFeature -ceq 'Energy saver'
    Assert-Check ($homeSaver.Title -ceq $saverFeature -and $homeSaver.Command.Name -ceq "Open $saverFeature settings") 'Home saver uses the Windows feature name and offers Settings'
    $until = [DateTime]::UtcNow.AddSeconds(8)
    do {
        $currentPower = $service.GetPowerStatus()
        $expectedSaver = if ($currentPower.IsBatterySaverOn) { 'On' }
            elseif (!$modernSaver -and $currentPower.HasBattery -eq $false) { 'No battery detected' }
            elseif ($null -eq $currentPower.IsBatterySaverOn) { 'Windows has not reported the current state' }
            elseif (!$modernSaver -and $currentPower.IsPluggedIn) { 'Off while plugged in' }
            else { 'Off' }
        $actualIcon = $batteryIcon.Invoke($null, @($currentPower)).Dark.Icon
        $batteryRow = $powerPage.GetItems() | Where-Object Title -eq 'Battery'
        $matched = $powerBand.Icon.Dark.Icon -ceq $actualIcon -and
            $powerBand.Command.GetItems()[0].Icon.Dark.Icon -ceq $actualIcon -and $batteryRow.Icon.Dark.Icon -ceq $actualIcon
        $saverMatched = $homeSaver.Subtitle -ceq $expectedSaver
        if (!$matched -or !$saverMatched) { Start-Sleep -Milliseconds 100 }
    } while ((!$matched -or !$saverMatched) -and [DateTime]::UtcNow -lt $until)
    Assert-Check $matched 'Dock band, shortcut and Battery row agree with the Windows power reading'
    Assert-Check $saverMatched 'Home saver subtitle reports the current Windows state'
    $monitor = $assembly.GetType('JPSoftworks.SystemCenterExtension.EnergySaverMonitor')
    if ($modernSaver) {
        $fixturePower.IsPluggedIn = $true
        $fixturePower.IsBatterySaverOn = $true
        Assert-Check ($modeCommands.Invoke($powerPage,@($fixturePower)).Count -eq 0) 'Home hides power commands while Energy saver locks mode selection'
    }
    $decodeSaver = $monitor.GetMethod('DecodeStatus', $static)
    Assert-Check ($decodeSaver.Invoke($null, @($true, 1, $false)) -and $decodeSaver.Invoke($null, @($true, 2, $false))) 'Modern standard and high savings override the legacy off flag'
    Assert-Check ($decodeSaver.Invoke($null, @($true, 0, $true)) -eq $false -and $null -eq $decodeSaver.Invoke($null, @($true, -1, $false))) 'Modern saver distinguishes off from an unavailable reading'
    Assert-Check ($decodeSaver.Invoke($null, @($false, -1, $true)) -and $decodeSaver.Invoke($null, @($false, 0, $true)) -eq $false) 'Legacy battery saver falls back to system power status'
    if ($power.AvailableModes.Count -and $modernSaver -and $power.IsBatterySaverOn) {
        Assert-Check (($powerRows | Where-Object Title -eq 'Power mode').Subtitle.Contains('Turn off Energy saver') -and
            'Set mode' -cnotin $powerRows.Command.Name) 'Active Energy saver explains locked power modes and hides unavailable actions'
    } elseif ($power.AvailableModes.Count) {
        $source = if ($power.IsPluggedIn) { 'Plugged in' } else { 'On battery' }
        Assert-Check (($powerRows | Where-Object Subtitle -ceq "Current - $source").Count -eq 1 -and
            'Power Plans' -notin $powerRows.Section) 'Power shows the selected source preference with modes first'
    } elseif ($power.AvailablePlans.Count) {
        Assert-Check ('Power Plans' -in $powerRows.Section) 'Power offers fallback plans when modes are unavailable'
    }
    if ($modernSaver -or $power.HasBattery) {
        $saverName = if ($modernSaver) { 'Energy saver' } else { 'Battery saver' }
        $saverRow = $powerRows | Where-Object Title -eq $saverName
        $saverStatus = if ($null -eq $power.IsBatterySaverOn) { 'Windows has not reported' } elseif ($power.IsBatterySaverOn) { 'On' } else { 'Off' }
        $settingsCommand = "Open $saverName settings"
        $saverDirection = if ($power.IsBatterySaverOn) { 'off' } else { 'on' }
        $expectedCommand = if ($power.CanToggleEnergySaver -and $null -ne $power.IsBatterySaverOn) { "Turn $saverDirection" } else { 'Settings' }
        Assert-Check ($saverRow.Command.Name -eq $expectedCommand -and $saverRow.Subtitle.StartsWith($saverStatus) -and
            (!$power.CanToggleEnergySaver -or $settingsCommand -in $saverRow.MoreCommands.Title)) 'Saver row offers a direct switch when available and always offers Settings'
        $threshold = $service.GetEnergySaverBatteryThreshold($power.HasBattery)
        if ($null -ne $threshold -and $threshold.Item3) {
            Assert-Check ('Activate at 30%' -in $saverRow.MoreCommands.Title -and
                'Never activate automatically' -in $saverRow.MoreCommands.Title -and
                'Always activate on battery' -in $saverRow.MoreCommands.Title) 'Writable battery thresholds expose the automatic presets'
        } else {
            Assert-Check (!($saverRow.MoreCommands | Where-Object Title -ne $settingsCommand)) 'Unavailable battery thresholds expose no write commands'
        }
    } else {
        Assert-Check ('Battery saver' -notin $powerRows.Title) 'Legacy desktops omit unsupported battery saver'
    }
    Assert-Check ($null -eq $service.GetEnergySaverBatteryThreshold($false) -and
        $service.SetEnergySaverBatteryThreshold([guid]::Empty, 30).Contains('could not apply')) 'Batteryless reads and stale power plans cannot write a threshold'

    $display = $assembly.GetType('JPSoftworks.SystemCenterExtension.DisplayControls')
    $projection = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.projection').Command.GetItems()
    Assert-Check ('Turn off monitors' -in $projection.Title -and 'Display settings' -in $projection.Title) 'Display tools share the Cast and projection page'
    Assert-Check (@($projection | Where-Object Title -match 'presentation mode').Count -ge 1) 'Projection reports presentation mode or offers its controls'
    $decode = $display.GetMethod('DecodeHdrState', $static)
    $wideColor = $decode.Invoke($null, @([uint32]0x43, [uint32]1))
    $preferred = $decode.Invoke($null, @([uint32]0x31, [uint32]0))
    $activeHdr = $decode.Invoke($null, @([uint32]0x33, [uint32]2))
    $policy = $decode.Invoke($null, @([uint32]0x19, [uint32]0))
    Assert-Check ($wideColor.Availability -eq 'Unsupported') 'Wide-gamut SDR alone does not enable an HDR toggle'
    Assert-Check ($preferred.Availability -eq 'Supported' -and $preferred.Enabled -and !$preferred.Active) 'HDR preference survives temporary SDR output'
    Assert-Check ($activeHdr.Enabled -and $activeHdr.Active) 'Active HDR is distinguished from the saved preference'
    Assert-Check ($policy.Availability -eq 'LimitedByPolicy') 'Windows HDR policy prevents a toggle'
    $adapterId = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.DisplayAdapterId'))
    $hdrState = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.HdrState'))
    $stale = [Activator]::CreateInstance($assembly.GetType('JPSoftworks.SystemCenterExtension.DisplayHdrTarget'),
        @($adapterId, [uint32]::MaxValue, '', 'Disconnected display', $hdrState))
    $message = $display.GetMethod('SetHdrEnabled', $static).Invoke($null, @($stale, $true))
    Assert-Check ($message.Contains('configuration changed')) 'Stale HDR target is rejected before changing display settings'
    $projectionPage = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.projection').Command
    $hdrId = 'com.jpsoftworks.cmdpal.systemcenter.actions.hdr.toggle'
    $homeHdr = [Activator]::CreateInstance($provider.GetCommandItem($hdrId).GetType(),$flags,$null,@($projectionPage),$null)
    $savedHdrId = $previousCommandPrefix + 'actions.hdr.toggle'
    $savedHdr = [Activator]::CreateInstance($registrations.Display.GetCommandItem($savedHdrId).GetType(),$flags,$null,@($homeHdr,$savedHdrId),$null)
    $initialHdrCommand = $savedHdr.Command
    $refreshHdr = $homeHdr.GetType().GetMethod('Refresh',$flags)
    $hdrMethod = $projectionPage.GetType().GetMethods($flags) | Where-Object { $_.Name -ceq 'ToggleHdr' -and $_.GetParameters().Length -eq 1 }
    $targetList = [Activator]::CreateInstance($hdrMethod.GetParameters()[0].ParameterType)
    $null = $targetList.Add($stale)
    $hdrResult = $hdrMethod.Invoke($projectionPage,@(,$targetList))
    Assert-Check ($hdrResult.Kind -eq 'ShowToast' -and $hdrResult.Args.Message -like '*No adjustable*') 'Home HDR explains when no display can change'
    foreach ($name in 'Monitor A','Monitor B') {
        $targetList.Add([Activator]::CreateInstance($stale.GetType(),@($adapterId,[uint32]$targetList.Count,"fixture-$name",$name,$activeHdr)))
    }
    $hdrResult = $hdrMethod.Invoke($projectionPage,@(,$targetList))
    Assert-Check ($hdrResult.Kind -eq 'Confirm' -and $hdrResult.Args.PrimaryCommand.Name -ceq 'Choose display') 'With two eligible displays Home HDR offers a display picker'
    $refreshHdr.Invoke($homeHdr,@(,$targetList))
    $dockHdr = $homeHdr.GetType().GetProperty('DockAction',$flags).GetValue($homeHdr)
    Assert-Check ($homeHdr.Command.PSObject.Methods['GetItems'] -and $homeHdr.Command.Id -ceq $hdrId -and
        [object]::ReferenceEquals($dockHdr.Command,$homeHdr.Command) -and
        $homeHdr.Subtitle -ceq '2 of 2 HDR displays enabled') 'With several HDR displays Enter opens the picker directly'
    Assert-Check ($initialHdrCommand -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] -and
        $savedHdr.Command -is [Microsoft.CommandPalette.Extensions.IListPage] -and $savedHdr.Command.Id -ceq $savedHdrId -and
        [object]::ReferenceEquals($savedHdr.Command,$savedHdr.Command)) 'Restored HDR pin switches to the display picker'
    $targetList.RemoveAt(2)
    $refreshHdr.Invoke($homeHdr,@(,$targetList))
    $hdrResult = $hdrMethod.Invoke($projectionPage,@(,$targetList))
    Assert-Check ($homeHdr.Command.PSObject.Methods['Invoke'] -and $homeHdr.Command.Id -ceq $hdrId -and
        [object]::ReferenceEquals($dockHdr.Command,$homeHdr.Command) -and
        $homeHdr.Subtitle -ceq 'On - Monitor A' -and $hdrResult.Args.Message -like '*configuration changed*') 'One eligible HDR display toggles directly and revalidates the target'
    Assert-Check ($savedHdr.Command -is [Microsoft.CommandPalette.Extensions.IInvokableCommand] -and
        $savedHdr.Command.Id -ceq $savedHdrId -and $savedHdr.Subtitle -ceq $homeHdr.Subtitle) 'Restored HDR pin switches back to the direct toggle'

    $languageBand = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.dock.shortcut.input.language')
    $ready = [Diagnostics.Stopwatch]::StartNew()
    do {
        $layout = $service.GetInputLanguageStatus()
        $dockIcon = $dockLanguageIcon.Invoke($null, @($layout.Indicator)).Dark.Icon
        $fullIcon = $languageIcon.Invoke($null, @($layout.Indicator, $false)).Dark.Icon
        $item = $languageBand.Command.GetItems()[0]
        $matchesLayout = $item.Title -ceq $layout.Indicator -and $item.Subtitle -ceq "Keyboard - $($layout.CurrentDisplayName)" -and
            $item.Icon.Dark.Icon -ceq $dockIcon -and $languageBand.Icon.Dark.Icon -ceq $dockIcon -and $item.Command.Icon.Dark.Icon -ceq $fullIcon
        if ($matchesLayout) { break }
        Start-Sleep -Milliseconds 50
    } while ($ready.Elapsed.TotalSeconds -lt 5)
    Assert-Check $matchesLayout 'The dock and layout picker render the same full language code at their respective sizes'
    $layoutPickerRows = $item.Command.GetItems()
    $layoutHeadings = @($layoutPickerRows | Where-Object { $_.GetType().Name -ceq 'Separator' })
    Assert-Check (($layoutHeadings.Title -join '|') -ceq 'Installed layouts|Actions' -and
        ($layoutPickerRows[-2..-1].Title -join '|') -ceq 'Next input language|Open language settings') 'The layout picker lists layouts followed by the secondary actions'
    $languageFixture = [Activator]::CreateInstance($item.Command.GetType(),@($service,$null))
    $layoutType = $assembly.GetType('JPSoftworks.SystemCenterExtension.InputLanguageLayout')
    $layoutsBefore = [Array]::CreateInstance($layoutType,2)
    $layoutsAfter = [Array]::CreateInstance($layoutType,2)
    $layoutsBefore[0] = [Activator]::CreateInstance($layoutType,@('en','ENG','English','English (US)',$true))
    $layoutsBefore[1] = [Activator]::CreateInstance($layoutType,@('cs','CES','Czech','Czechia',$false))
    $layoutsAfter[0] = [Activator]::CreateInstance($layoutType,@('en','ENG','English','English (US)',$false))
    $layoutsAfter[1] = [Activator]::CreateInstance($layoutType,@('cs','CES','Czech','Czechia',$true))
    $applyLanguage = $languageFixture.GetType().GetMethod('ApplyStatus',$flags)
    $languageBefore = [Activator]::CreateInstance($layout.GetType(),@('en','English','ENG',$layoutsBefore))
    $languageAfter = [Activator]::CreateInstance($layout.GetType(),@('cs','Czech','CES',$layoutsAfter))
    $null = $applyLanguage.Invoke($languageFixture,@($languageBefore))
    $layoutRowsField = $languageFixture.GetType().GetField('_layoutItems',$flags)
    $layoutRows = $layoutRowsField.GetValue($languageFixture)
    Assert-Check ($layoutRows[0].Subtitle -ceq 'Current - English (US)' -and
        !$applyLanguage.Invoke($languageFixture,@($languageAfter)) -and
        [object]::ReferenceEquals($layoutRows,$layoutRowsField.GetValue($languageFixture)) -and
        $layoutRows[0].Subtitle -ceq 'English (US)' -and $layoutRows[1].Subtitle -ceq 'Current - Czechia') 'Current keyboard layout updates existing rows without requiring a list refresh'

    $layoutNoticeField = $languageFixture.GetType().GetField('_layoutNotice',$flags)
    $unknownLayouts = [Array]::CreateInstance($layoutType,2)
    $unknownLayouts[0] = $layoutsAfter[0]
    $unknownLayouts[1] = $layoutsBefore[1]
    $unknownLanguage = [Activator]::CreateInstance($layout.GetType(),@('','Unknown','???',$unknownLayouts))
    Assert-Check ($applyLanguage.Invoke($languageFixture,@($unknownLanguage)) -and
        [object]::ReferenceEquals($layoutRows,$layoutRowsField.GetValue($languageFixture)) -and
        $layoutRows[1].Subtitle -ceq 'Czechia' -and
        $layoutNoticeField.GetValue($languageFixture).Title -ceq 'Current layout unknown') 'An unknown layout adds a notice and clears the old marker'
    Assert-Check (!$applyLanguage.Invoke($languageFixture,@($unknownLanguage)) -and
        $applyLanguage.Invoke($languageFixture,@($languageBefore)) -and
        $null -eq $layoutNoticeField.GetValue($languageFixture) -and
        $layoutRows[0].Subtitle -ceq 'Current - English (US)') 'Identifying the current layout removes the notice'

    $emptyLayouts = [Array]::CreateInstance($layoutType,0)
    $emptyLanguage = [Activator]::CreateInstance($layout.GetType(),@('','Unknown','???',$emptyLayouts))
    Assert-Check ($applyLanguage.Invoke($languageFixture,@($emptyLanguage)) -and
        $layoutRowsField.GetValue($languageFixture).Count -eq 0 -and
        $layoutNoticeField.GetValue($languageFixture).Title -ceq 'No installed layouts available') 'An empty layout picker explains why there are no layout choices'
    $active = @($layout.AvailableLayouts | Where-Object IsCurrent)
    Assert-Check ($active.Count -le 1) 'Unique current layout'
    if ($layout.CurrentLayoutId -and $layout.AvailableLayouts.Count) {
        Assert-Check ($active.Count -eq 1 -and $active[0].LayoutId -ceq $layout.CurrentLayoutId) 'Foreground keyboard layout matches installed handle'
    }

    $ssid = 'office ${x} "guest"' + [char]9
    $optionType = $assembly.GetType('JPSoftworks.SystemCenterExtension.WifiNetworkOption')
    $option = [Activator]::CreateInstance($optionType, @($ssid, 45, $true, 'profile*one', $false, [guid]::NewGuid(), $null))
    $passwordType = $assembly.GetType('JPSoftworks.SystemCenterExtension.WifiPasswordPage')
    $passwordPage = [Activator]::CreateInstance($passwordType, @($service, $option, $null))
    $form = $passwordPage.GetContent()[0]
    $card = $form.TemplateJson | ConvertFrom-Json
    $data = $form.DataJson | ConvertFrom-Json
    Assert-Check ($card.body[0].text -ceq '${networkTitle}' -and $data.networkTitle -ceq "Join $ssid") 'SSID is literal card data'
    $invalid = $form.SubmitForm('{')
    Assert-Check ($invalid.Kind -eq 'ShowToast' -and $invalid.Args.Result.Kind -eq 'KeepOpen') 'Malformed password form stays recoverable'

    $basePage = $assembly.GetType('JPSoftworks.SystemCenterExtension.SystemCenterListPage')
    $networkPage = $provider.GetCommandItem('com.jpsoftworks.cmdpal.systemcenter.page.network').Command
    $nearbyRow = $networkPage.GetType().GetMethod('CreateNetworkItem',$flags).Invoke($networkPage, @($option))
    $radioActions = @($nearbyRow.MoreCommands | Where-Object Title -cin 'Toggle Wi-Fi', 'Toggle airplane mode')
    Assert-Check (($radioActions.Title -join '|') -ceq 'Toggle Wi-Fi|Toggle airplane mode' -and
        [object]::ReferenceEquals($radioActions[0].Command,$wifiItem.Command) -and
        [object]::ReferenceEquals($radioActions[1].Command,$airplaneItem.Command)) 'Nearby Wi-Fi menu uses the Home radio commands'
    $confirm = $basePage.GetMethod('ConfirmForget', $flags).Invoke($networkPage, @($option, [Action]{}))
    Assert-Check ($confirm.Kind -eq 'Confirm' -and $confirm.Args.Description.Contains('profile*one') -and $confirm.Args.IsPrimaryCommandCritical) 'Forget requires confirmation for the exact saved profile'

    $mapper = $assembly.GetType('JPSoftworks.SystemCenterExtension.WifiProfiles').GetMethod('GetAuthentication', $static)
    Assert-Check ($mapper.Invoke($null, @([uint32]7)).ToString() -ceq 'RsnaPsk') 'Native WPA2 personal security mapping'
    Assert-Check ($mapper.Invoke($null, @([uint32]9)).ToString() -ceq 'Wpa3Sae') 'Native WPA3 personal security mapping'

    $keyType = $assembly.GetType('JPSoftworks.SystemCenterExtension.WifiNetworkKey')
    $profileType = $assembly.GetType('JPSoftworks.SystemCenterExtension.WifiProfiles+Profile')
    $profiles = [Activator]::CreateInstance([Collections.Generic.Dictionary`2].MakeGenericType($keyType, $profileType))
    $matchWifi = $service.GetType().GetMethod('MatchConnectedNetwork', $static)
    function New-WifiKey([string] $Ssid, [string] $Authentication) {
        [Activator]::CreateInstance($keyType, @($Ssid,
            [Enum]::Parse($keyType.GetProperty('Authentication').PropertyType, $Authentication),
            [Enum]::Parse($keyType.GetProperty('Encryption').PropertyType, 'Ccmp')))
    }
    $profileKey = New-WifiKey 'Guest' 'RsnaPsk'
    $keys = [Array]::CreateInstance($keyType, 2)
    $keys[0] = New-WifiKey 'Guest' 'Wpa3Sae'
    $keys[1] = New-WifiKey 'guest' 'RsnaPsk'
    Assert-Check ($keys[0].Equals($matchWifi.Invoke($null,@($profileKey,$keys,$profiles)))) 'A unique case-sensitive SSID stays connected when scan and profile security differ'
    $keys[1] = New-WifiKey 'Guest' 'Open80211'
    Assert-Check ($null -eq $matchWifi.Invoke($null,@($profileKey,$keys,$profiles))) 'Ambiguous same-name Wi-Fi networks do not acquire a disconnect action'
    $keys[1] = $profileKey
    Assert-Check ($keys[1].Equals($matchWifi.Invoke($null,@($profileKey,$keys,$profiles)))) 'Security identifies the connected row when two networks share the SSID'
    $profiles.Add($keys[0], [Activator]::CreateInstance($profileType,@('active profile',$true)))
    Assert-Check ($keys[0].Equals($matchWifi.Invoke($null,@($profileKey,$keys,$profiles))) -and
        $null -eq $matchWifi.Invoke($null,@($null,$keys,$profiles))) 'The adapter connected profile resolves a tie only while the adapter is connected'
    $coldReport = [Array]::CreateInstance($keyType,0)
    Assert-Check ($keys[0].Equals($matchWifi.Invoke($null,@($profileKey,$coldReport,$profiles)))) 'A reopened adapter can verify its connected native profile before its first scan report'
    $profiles.Clear()
    Assert-Check ($profileKey.Equals($matchWifi.Invoke($null,@($profileKey,$coldReport,$profiles))) -and
        !$keys[0].Equals($matchWifi.Invoke($null,@($profileKey,$coldReport,$profiles)))) 'A cold adapter without a native match trusts only the exact connected profile'

    $wifiService = [Activator]::CreateInstance($service.GetType(), $true)
    $openField = $wifiService.GetType().GetField('_wifiAdapterOpen', $flags)
    $openResult = $openField.FieldType.GetGenericArguments()[0]
    $pendingOpen = [Activator]::CreateInstance([Threading.Tasks.TaskCompletionSource[object]].GetGenericTypeDefinition().MakeGenericType($openResult))
    $consent = $pendingOpen.Task.WaitAsync([TimeSpan]::FromSeconds(10))
    $openField.SetValue($wifiService, $consent)
    $wifiService.GetType().GetField('_wifiOpenRequestsAccess', $flags).SetValue($wifiService, $true)
    $openAdapter = $wifiService.GetType().GetMethod('OpenWifiAdapterAsync', $flags)
    $repeatAccess = $openAdapter.Invoke($wifiService, @($true,$true))
    $passiveStatus = $wifiService.GetWifiStatus()
    Assert-Check ([object]::ReferenceEquals($repeatAccess, $consent) -and !$repeatAccess.IsCompleted -and
        $null -ne $passiveStatus) 'Pending Wi-Fi consent is shared and status reads can finish before the user answers'
    $null = $pendingOpen.TrySetCanceled()
}
finally {
    $provider.Dispose()
}
