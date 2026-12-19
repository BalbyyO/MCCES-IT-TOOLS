@{
    RootModule        = 'Mod.ADRecovery.psm1'
    ModuleVersion     = '2.0.1'
    GUID              = 'c0a63f7e-5f1d-4c84-ae30-4b6f1d9c3003'
    Author            = 'MCCES-IT-TOOLS'
    CompanyName       = 'MCCES-IT-TOOLS'
    Copyright         = '(c) MCCES-IT-TOOLS. All rights reserved.'
    Description       = 'Reason-ticket-enforced Encrypted/Legacy LAPS lookup & history, RBAC decryption diagnostics, BitLocker multi-key lookup, Room Escrow Scan, and gated Online PIN Reset.'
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
