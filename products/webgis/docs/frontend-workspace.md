# WebGIS Workspace Frontend (open-source reimplementation)

The former sidebar/map shell was replaced with a full-screen operations workspace modeled on the reference `client-app` UX and placement, using only our open-source stack: React 19, TypeScript, Vite, Ant Design, OpenLayers, Zustand, TanStack Query and existing .NET APIs. No Esri/ArcGIS, Kendo UI, MUI or other paid UI/map products are used.

## Placement (same as reference)

- **Right launcher rail:** two systems — «پایش» (PM) and «سما» (GIS/WebGIS). Clicking a system opens its tool menu.
- **Top center map toolbar:** map profiles, basemaps, feature-info toggle (`i`), clear graphics, previous/next view, zoom controls and rectangle zoom.
- **Header:** organization, settings gear with nested settings categories, help/training/standards, notification cartable, language switch, user and logout.
- **Floating plugin windows:** measurement, labeling, tooltip, analytics and PM modules open as movable-style floating windows; native GIS tools open their map panels/docks.
- **Bottom:** coordinate/measure strip, attribute table dock and spatial-entry/monitoring docks remain pinned to the lower edge.

## Capability map

| Reference area | Implementation |
| --- | --- |
| Core map, layers, basemaps, legend, coordinates, history, zoom | `MapPage.tsx` + OpenLayers engine, area-grouped layer tree, attribute table, identify `i` toggle, asset file modal |
| Symbology / thematic | MapPage thematic panel + full symbology editor (`map/symbology.tsx`) |
| Labeling / tooltip | New labeling & tooltip tool windows applying per-layer map prefs |
| Search / filter / query | MapPage search panel (AND/OR conditions, operators, unique values, filter/query modes) |
| Measurement | New distance/area/location tool wired to map draw engine |
| Print | MapPage print panel (layouts, title fields, legend, basemap, labels, PDF/PNG) |
| External graphics | MapPage external ZIP/Shapefile/GDB upload, list, visibility, color, delete, identify |
| Profiles | MapPage profile save/apply/default/delete + profile builder |
| SAMA reports | Existing reports page embedded in the workspace window |
| Export to mobile | New 5-step wizard (layers, security/IMEI/password, map info, settings, JSON/KML/CSV package + history record) |
| Disa identify / asset file | Identify popup → پرونده تجهیز with technical data, defects, documents, operations/goods and history tabs; register defect action |
| PM — programs & workbench | Visit/service programs, workbench folders, workflow timeline, approve/return, scoring, CRUD, prints, map |
| PM — service program collections | Collections CRUD, program membership, human resources/machinery/intermittent-time resources |
| PM — disa reports (line & post) | Existing/serviced defect & operation reports, saved tabs, filters, list/cluster/heatmap/single previews, map, expandable details, CSV |
| PM — trees & defectiveness | Network tree and defect tree CRUD, docs, map; defectiveness analytics |
| PM — tracking | Filters and SVG path preview; draws GPS track on main map |
| PM — mobile import/history | Upload staging, apply to GIS change queue, history progress, refresh/cancel/retry |
| PM — aggregate invoices | Invoices + aggregate creation, totals, scoring, workflow, history, printable PDF view |
| PM — update GIS data | Pending change review tabs, bulk approve/reject, map location, conflicts |
| PM — incidents | List/editor, severity/status, location, map, attachment, print |
| PM — service/test report | Bay readiness table, readiness chart, service/test programs, bay detail/tests, print/map |
| PM — analytical reports | Built-in analytics dashboards replacing empty/paid Metabase dependency: overview, defects, operations, finance, export/print |
| Settings (admin) | Nested gear menu + `/app/settings?section=…`; 44 sections covering human resources, contractors, units, contracts, price lists, equipment, defects, visits/services, goods, workflows, labs/instruments, base layers, logs, quick-search/mobile/spatial settings, restore |
| Help & training | Existing help page (PDF guides, videos, tips) reachable from header menu |

## Demo data

PM records and settings use a local persisted Zustand store (`workspace/pmStore.ts`, `webgis.pm.demo.v5`) seeded with realistic organizational data, while GIS features/layers/auth remain backed by the WebGIS/UAMS services. «بازیابی داده نمونه» in settings restores the seed.
