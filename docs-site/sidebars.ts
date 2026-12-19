import type {SidebarsConfig} from '@docusaurus/plugin-content-docs';

const sidebars: SidebarsConfig = {
  installSidebar: [
    'intro',
    {
      type: 'category',
      label: 'Install & Configure (Lead Admin)',
      collapsed: false,
      items: [
        'install/prerequisites',
        'install/prebuilt-release',
        'install/jumpbox-setup',
        'install/code-signing',
        'install/cucm-exchange-setup',
        'install/first-run-configuration',
        'install/adapting-to-your-org',
        'install/aria-logs-integration',
      ],
    },
  ],
  maintenanceSidebar: [
    {
      type: 'category',
      label: 'Maintenance & Security Runbooks',
      collapsed: false,
      items: [
        'maintenance/upgrades-and-signing',
        'maintenance/secret-and-config-lifecycle',
        'maintenance/aria-alerts-runbook',
        'maintenance/cisa-kev-compliance',
        'maintenance/troubleshooting',
      ],
    },
  ],
  userGuideSidebar: [
    {
      type: 'category',
      label: 'Operator User Guide (IT Admin)',
      collapsed: false,
      items: [
        'user-guide/interface-tour',
        'user-guide/bulk-class-users',
        'user-guide/computer-lifecycle',
        'user-guide/recovery-vault',
        'user-guide/instructor-room-swap',
        'user-guide/gpo-inspector',
        'user-guide/network-diagnostics',
        'user-guide/managing-mappings',
      ],
    },
  ],
  referenceSidebar: [
    {
      type: 'category',
      label: 'Technical Reference',
      collapsed: false,
      items: [
        'reference/event-id-catalog',
        'reference/configuration-schema',
        'reference/naming-and-security-rules',
        'reference/iis-hosting',
      ],
    },
  ],
};

export default sidebars;
