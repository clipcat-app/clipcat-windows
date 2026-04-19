param(
    [int]$Port = 8080,
    [string]$RuleName = "Clipcat_Tcp_In"
)

Write-Host "Adding firewall rule for TCP port $Port on Private networks..."

$ruleParams = @{
    DisplayName = $RuleName
    Direction   = 'Inbound'
    Action      = 'Allow'
    Protocol    = 'TCP'
    LocalPort   = $Port
    Profile     = 'Private'
    ErrorAction = 'SilentlyContinue'
}

New-NetFirewallRule @ruleParams | Out-Null

if ($?) {
    Write-Host "Firewall rule added (or already exists)."
} else {
    Write-Host "Failed to add firewall rule. Try running PowerShell as Administrator."
}
