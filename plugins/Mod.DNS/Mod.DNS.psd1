@{
    RootModule        = 'Mod.DNS.psm1'
    ModuleVersion     = '2.0.1'
    GUID              = 'e6b83f20-7d4c-4b9f-a013-5c6f9e2b6001'
    Author            = 'MCCES-IT-TOOLS'
    CompanyName       = 'MCCES-IT-TOOLS'
    Copyright         = '(c) MCCES-IT-TOOLS. All rights reserved.'
    Description       = 'Strictly Read-Only DNS Records Explorer & Hygiene Scanner for MCCES-IT-TOOLS (WSMan CimSession with 15s timeout).'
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
