import {themes as prismThemes} from 'prism-react-renderer';
import type {Config} from '@docusaurus/types';
import type * as Preset from '@docusaurus/preset-classic';

const config: Config = {
  title: 'MCCES-IT-TOOLS',
  tagline: 'Air-Gapped Windows Server 2022 Jump Box · Tier 1 / Tier 2 Operations Console (v2.0.1)',
  favicon: 'img/favicon.svg',

  url: 'https://balbyyo.github.io',
  baseUrl: process.env.DOCS_BASE_URL ?? '/',
  organizationName: 'BalbyyO',
  projectName: 'MCCES-IT-TOOLS',

  onBrokenLinks: 'throw',

  i18n: {
    defaultLocale: 'en',
    locales: ['en'],
  },

  markdown: {
    mermaid: true,
    hooks: {
      onBrokenMarkdownLinks: 'throw',
    },
  },

  themes: [
    '@docusaurus/theme-mermaid',
    [
      '@easyops-cn/docusaurus-search-local',
      {
        hashed: true,
        indexDocs: true,
        indexBlog: false,
        indexPages: true,
        docsRouteBasePath: '/docs',
        highlightSearchTermsOnTargetPage: true,
        explicitSearchResultPath: true,
      },
    ],
  ],

  presets: [
    [
      'classic',
      {
        docs: {
          sidebarPath: './sidebars.ts',
          routeBasePath: 'docs',
        },
        blog: false,
        theme: {
          customCss: './src/css/custom.css',
        },
      } satisfies Preset.Options,
    ],
  ],

  themeConfig: {
    colorMode: {
      defaultMode: 'dark',
      disableSwitch: false,
      respectPrefersColorScheme: false,
    },
    docs: {
      sidebar: {
        hideable: true,
        autoCollapseCategories: false,
      },
    },
    navbar: {
      title: 'MCCES-IT-TOOLS',
      logo: {
        alt: 'MCCES-IT-TOOLS Shield Logo',
        src: 'img/logo.svg',
      },
      items: [
        {
          type: 'docSidebar',
          sidebarId: 'installSidebar',
          position: 'left',
          label: 'Install & Configure',
        },
        {
          type: 'docSidebar',
          sidebarId: 'maintenanceSidebar',
          position: 'left',
          label: 'Maintenance & Security',
        },
        {
          type: 'docSidebar',
          sidebarId: 'userGuideSidebar',
          position: 'left',
          label: 'Operator User Guide',
        },
        {
          type: 'docSidebar',
          sidebarId: 'referenceSidebar',
          position: 'left',
          label: 'Reference',
        },
        {
          href: 'https://github.com/BalbyyO/MCCES-IT-TOOLS',
          label: 'GitHub',
          position: 'right',
        },
      ],
    },
    footer: {
      style: 'dark',
      links: [
        {
          title: 'Setup & Operations',
          items: [
            {label: 'Architecture Overview', to: '/docs/intro'},
            {label: 'First-Time Installation', to: '/docs/install/jumpbox-setup'},
            {label: 'Operator User Guide', to: '/docs/user-guide/interface-tour'},
          ],
        },
        {
          title: 'Governance & Maintenance',
          items: [
            {label: 'Upgrades & Release Signing', to: '/docs/maintenance/upgrades-and-signing'},
            {label: 'Aria Logs Alert Runbooks', to: '/docs/maintenance/aria-alerts-runbook'},
            {label: 'Config & Secret Lifecycle', to: '/docs/maintenance/secret-and-config-lifecycle'},
          ],
        },
        {
          title: 'Technical Reference',
          items: [
            {label: 'Event ID Catalog (1001–7099)', to: '/docs/reference/event-id-catalog'},
            {label: 'JSON Config Schemas', to: '/docs/reference/configuration-schema'},
            {label: 'IIS Offline Hosting', to: '/docs/reference/iis-hosting'},
          ],
        },
      ],
      copyright: 'MCCES-IT-TOOLS · Self-Contained Intranet Documentation (Zero External Network Dependencies)',
    },
    prism: {
      theme: prismThemes.github,
      darkTheme: prismThemes.vsDark,
      additionalLanguages: ['powershell', 'csharp', 'json', 'ini', 'xml-doc'],
    },
    mermaid: {
      theme: {
        light: 'neutral',
        dark: 'dark',
      },
    },
  } satisfies Preset.ThemeConfig,
};

export default config;
