@{
    RootModule        = 'Mod.ADUsers.psm1'
    ModuleVersion     = '2.0.1'
    GUID              = 'a8e41f5c-3d9b-4a62-8c1e-2f4d9b7a1001'
    Author            = 'MCCES-IT-TOOLS'
    CompanyName       = 'MCCES-IT-TOOLS'
    Copyright         = '(c) MCCES-IT-TOOLS. All rights reserved.'
    Description       = 'Smartcard-enforced Active Directory user provisioning with dual UPN modes, dynamic child-OU override, and offboarding move support.'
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
