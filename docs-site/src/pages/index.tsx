import React from 'react';
import Link from '@docusaurus/Link';
import Layout from '@theme/Layout';
import styles from './index.module.css';

interface PillarItem {
  tag: string;
  title: string;
  description: string;
  links: {label: string; to: string}[];
}

const pillars: PillarItem[] = [
  {
    tag: 'Lead Administrators',
    title: 'First-Time Installation & Hardening',
    description:
      'Provision the DISA STIG-hardened Windows Server 2022 Jump Box, configure Authenticode release signing, seal CUCM AXL secrets via DPAPI-NG, and complete initial RBAC bindings.',
    links: [
      {label: 'Architecture Overview →', to: '/docs/intro'},
      {label: 'Prerequisites & STIG Baseline →', to: '/docs/install/prerequisites'},
      {label: 'Jump Box Deployment & Setup →', to: '/docs/install/jumpbox-setup'},
      {label: 'First-Run Tier 1 & Tier 2 Config →', to: '/docs/install/first-run-configuration'},
      {label: 'Adapting to Your Organization →', to: '/docs/install/adapting-to-your-org'},
    ],
  },
  {
    tag: 'Operators & Shift Techs',
    title: 'Day-to-Day Operator User Guide',
    description:
      'Annotated walkthroughs for bulk student provisioning & teardown, barcode/serial computer rebuilds, ticket-gated LAPS/BitLocker recovery, and instructor Cisco 8811 swaps.',
    links: [
      {label: 'Workbench Interface Tour →', to: '/docs/user-guide/interface-tour'},
      {label: 'Bulk Class Users & Teardown →', to: '/docs/user-guide/bulk-class-users'},
      {label: 'GPO Inspector (Read-Only) →', to: '/docs/user-guide/gpo-inspector'},
      {label: 'DNS, DHCP & 360° Host Lookup →', to: '/docs/user-guide/network-diagnostics'},
      {label: 'Recovery Vault & PIN Reset →', to: '/docs/user-guide/recovery-vault'},
    ],
  },
  {
    tag: 'Sustainment & SOC',
    title: 'Maintenance, Audits & Reference',
    description:
      'Execute zero-downtime upgrades, audit config snapshots with 1-click rollback, respond to VMware Aria Operations for Logs alerts, and host this site offline in IIS.',
    links: [
      {label: 'Upgrades & Release Re-Signing →', to: '/docs/maintenance/upgrades-and-signing'},
      {label: 'Aria Logs Alert Triage Runbooks →', to: '/docs/maintenance/aria-alerts-runbook'},
      {label: 'Complete Event ID Catalog (1001–7099) →', to: '/docs/reference/event-id-catalog'},
      {label: 'Air-Gapped IIS Intranet Hosting →', to: '/docs/reference/iis-hosting'},
    ],
  },
];

export default function Home(): React.JSX.Element {
  return (
    <Layout
      title="Home"
      description="Comprehensive administrator & operator manual for MCCES-IT-TOOLS on DISA STIG-hardened Windows Server 2022.">
      <header className={styles.heroBanner}>
        <div className="container">
          <div className={styles.heroBadge}>v2.0.1 · Air-Gapped · Smartcard-Enforced · .NET 10 + PowerShell 7.6</div>
          <h1 className={styles.heroTitle}>MCCES-IT-TOOLS Documentation</h1>
          <p className={styles.heroSubtitle}>
            Unified Tier 1 / Tier 2 Jump-Box Operations Console documentation covering Active Directory, Read-Only GPO Inspector,
            DNS &amp; DHCP Diagnostics, Encrypted LAPS &amp; BitLocker Recovery, Exchange SE 15.2, and Cisco CUCM 15.0.
          </p>
          <div className={styles.buttons}>
            <Link className="button button--primary button--lg" to="/docs/install/jumpbox-setup">
              Lead Admin: First-Time Install
            </Link>
            <Link className="button button--secondary button--lg" to="/docs/user-guide/interface-tour">
              Operator Guide (Screenshots)
            </Link>
            <Link className="button button--outline button--secondary button--lg" to="/docs/reference/event-id-catalog">
              Event ID Reference
            </Link>
          </div>
        </div>
      </header>
      <main className={styles.pillarsSection}>
        <div className="container">
          <div className="row">
            {pillars.map((pillar) => (
              <div key={pillar.title} className="col col--4 margin-bottom--lg">
                <div className={styles.pillarCard}>
                  <div>
                    <div className={styles.pillarTag}>{pillar.tag}</div>
                    <h3>{pillar.title}</h3>
                    <p>{pillar.description}</p>
                  </div>
                  <div className={styles.pillarLinks}>
                    {pillar.links.map((item) => (
                      <Link key={item.to} to={item.to}>
                        {item.label}
                      </Link>
                    ))}
                  </div>
                </div>
              </div>
            ))}
          </div>
        </div>
      </main>
    </Layout>
  );
}
