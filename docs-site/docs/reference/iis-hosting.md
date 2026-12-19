---
id: iis-hosting
title: Air-Gapped IIS Intranet Hosting
sidebar_position: 4
---

# Air-Gapped IIS Intranet Hosting Guide

This documentation site compiles to a 100% static bundle (`docs-site/build/`) with offline local search (`@easyops-cn/docusaurus-search-local`), bundled Mermaid SVG rendering, system CSS font stacks, and **zero external CDN, font, or analytics network requests**.

## Step 1: Build the Static Bundle

On any workstation with Node.js `>= 20`:

```powershell
Set-Location .\docs-site
npm ci
# Air-gapped IIS root hosting (default baseUrl: '/')
npm run build

# Or for GitHub Pages under https://balbyyo.github.io/MCCES-IT-TOOLS/
$env:DOCS_BASE_URL = '/MCCES-IT-TOOLS/'
npm run build
```

All HTML, JS, CSS, SVG diagrams, annotated WPF PNG screenshots, and the prebuilt offline search index are emitted to `docs-site\build\`—including a preconfigured IIS `web.config`.

## Step 2: Deploy to an Internal Windows Server 2022 IIS Site

Copy `docs-site\build\*` onto your enclave web server (e.g., `C:\inetpub\wwwroot\mcces-it-tools-docs\`):

```powershell
Install-WindowsFeature -Name Web-Server, Web-Static-Content, Web-Http-Errors

New-Item -Path 'C:\inetpub\wwwroot\mcces-it-tools-docs' -ItemType Directory -Force
Copy-Item -Path '.\docs-site\build\*' -Destination 'C:\inetpub\wwwroot\mcces-it-tools-docs' -Recurse -Force
```

Create an IIS Site or Virtual Application bound to HTTPS using your internal Enterprise Web Server certificate:

```powershell
Import-Module WebAdministration
New-Website -Name 'mcces-it-tools-docs' `
    -PhysicalPath 'C:\inetpub\wwwroot\mcces-it-tools-docs' `
    -Port 443 `
    -Protocol https `
    -HostHeader 'workbench-docs.corp.example.local'
```

## Included IIS Security Headers (`static/web.config`)

The pre-packaged `web.config` enforces STIG-aligned HTTP hardening and MIME types for offline search JSON assets:

- `Content-Security-Policy`: `default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; connect-src 'self';`
- `X-Content-Type-Options: nosniff`
- `X-Frame-Options: SAMEORIGIN`
- `Referrer-Policy: no-referrer`
- `.json`, `.svg`, and `.webp` static content MIME mappings plus custom `/404.html` routing.
