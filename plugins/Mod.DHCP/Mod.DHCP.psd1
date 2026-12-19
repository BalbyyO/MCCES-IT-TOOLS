@{
    RootModule        = 'Mod.DHCP.psm1'
    ModuleVersion     = '2.0.1'
    GUID              = 'f7c94a31-8e5d-4c0a-b124-6d7a0f3c7001'
    Author            = 'MCCES-IT-TOOLS'
    CompanyName       = 'MCCES-IT-TOOLS'
    Copyright         = '(c) MCCES-IT-TOOLS. All rights reserved.'
    Description       = 'DHCP Diagnostics & Gated Reservations/Leases Manager for MCCES-IT-TOOLS (WSMan CimSession with 15s timeout).'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'Get-PluginManifest',
        'Test-PluginPreFlight',
        'Invoke-PluginAction'
    )
    CmdletsToExport   = @()
    VariablesToExport = @()
    AliasesToExport   = @()
}
