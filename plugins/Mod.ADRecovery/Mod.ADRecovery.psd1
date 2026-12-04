@{
    RootModule        = 'Mod.ADRecovery.psm1'
    ModuleVersion     = '1.0.1'
    GUID              = 'c0a63f7e-5f1d-4c84-ae30-4b6f1d9c3003'
    Author            = 'MCCES-IT-TOOLS'
    CompanyName       = 'MCCES-IT-TOOLS'
    Copyright         = '(c) MCCES-IT-TOOLS. All rights reserved.'
    Description       = 'Reason-ticket-enforced Windows/Legacy LAPS lookup, LAPS force-expire, and BitLocker recovery lookup plugin.'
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
