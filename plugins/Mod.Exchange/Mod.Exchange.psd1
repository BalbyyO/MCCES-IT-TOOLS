@{
    RootModule        = 'Mod.Exchange.psm1'
    ModuleVersion     = '2.0.1'
    GUID              = 'd1b74a8f-6a2e-4d95-bf41-5c7a2e0d4004'
    Author            = 'MCCES-IT-TOOLS'
    CompanyName       = 'MCCES-IT-TOOLS'
    Copyright         = '(c) MCCES-IT-TOOLS. All rights reserved.'
    Description       = 'Exchange SE 15.2 Kerberos WinRM implicit remoting plugin for mailbox provisioning and class teardown.'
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
