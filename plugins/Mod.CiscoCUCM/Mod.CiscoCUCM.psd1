@{
    RootModule        = 'Mod.CiscoCUCM.psm1'
    ModuleVersion     = '1.0.0'
    GUID              = 'e2c85b9a-7b3f-4e06-c052-6d8b3f1e5005'
    Author            = 'MCCES-IT-TOOLS'
    CompanyName       = 'MCCES-IT-TOOLS'
    Copyright         = '(c) MCCES-IT-TOOLS. All rights reserved.'
    Description       = 'Cisco CUCM 15.0 AXL SOAP & Extension Mobility plugin for Jabber CSF provisioning, 8811 Room Swap, and teardown.'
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
