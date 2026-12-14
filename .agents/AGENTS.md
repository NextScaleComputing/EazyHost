# Code Structure & Refactoring Rules

## 1. Code Refactoring & Method Length
- Keep methods and functions concise and focused on a single responsibility.
- Target a maximum length of **15 lines per method** where feasible.
- Extract complex logic into private helper methods or dedicated service classes.

## 2. Business Logic & Architecture
- Keep Controllers and APIs thin and focused on HTTP request/response orchestration.
- Encapsulate all core business logic inside **Repository** or **Service** layers.
- **API Folder Structure & Path Alignment**:
  - Always verify alignment between folder names and URL route paths when adding or updating APIs.
  - Distinguish between **Singular** folders (e.g., `Brand/`, `Store/`, `Project/`, `Product/`, `PriceList/`) for resource-scoped endpoints (e.g., `/API/V1/Brands/{BrandId}/Products/{ProductId}/Info`) and **Plural** folders/controllers (e.g., `Brands/`, `Stores/`, `ProductsController`) for top-level collection endpoints (e.g., `/API/V1/Brands/{BrandId}/Products`).
- **API Form Model / DTO**:
  - API Controller methods that receive input for Create or Update operations must always accept a **Model / DTO** (`[FromForm] MyFormModel model`) rather than individual separate parameters, keeping code clean, structured, and easy to maintain.
- **Base Controller & Repository Inheritance (`AdvanceMaker.API`)**:
  - New or updated endpoints in `AdvanceMaker.API/V1/` must inherit from the module's base controller (e.g., `API_Brand_BaseController`, `API_Store_BaseController`, `API_Project_BaseController`, `_API_BaseController`) and access data through the domain repository (e.g., `BrandRepository`, `StoreRepository`, `AdvanceMakerRepository`) rather than instantiating a `DbContext` directly.
- **API URL, Logo URL & Token Refresh (`AdvanceMaker.Web`)**:
  - Always use `ApiConstants` (`AdvanceMaker.Web/Constants/ApiConstants.cs`) for `ApiUrl`, `ApiBaseUrl`, and `CdnUrl` — never hardcode API or CDN URLs. For brand logos, use `ApiUrl` (`{ApiUrl}/Brands/{brandId}/logo`), not `CdnUrl`.
  - When calling APIs from `AdvanceMaker.Web` services, use the named `HttpClient` `"AdvanceMakerApi"` so `TokenRefreshHandler` handles `401` token refresh automatically.
- **Domain Terminology & Model Prefixes**:
  - Use domain terms consistently: `Maker` = End User, `Vendor` = Manufacturer.
  - Keep module prefixes on entity classes (e.g., `Store*`, `Brand*`, `Maker*`).
- **Central Package Management (`.NET 10.0`)**:
  - NuGet package versions are managed centrally in `AdvanceMaker/Directory.Packages.props` (`ManagePackageVersionsCentrally`). Do NOT add inline `Version="..."` attributes inside `.csproj` files.

## 3. Clean UI & Front-End Structure
- Keep HTML views clean and modularized using **Partial Views** (`_PartialName.cshtml`).
- Always use Tailwind instead of custom CSS. Do not use inline CSS.
- **Reuse Shared UI Templates & Helper Models**:
  - Before building custom markup, always reuse the existing shared templates and helper models in `AdvanceMaker.Web/Views/Shared/Templates/` and `AdvanceMaker.Web/Helper/` (e.g., `_PageHeader_Template.cshtml`, `_Breadcrumb_Template.cshtml`, `_DxDataGrid.cshtml`, `_CardGrid.cshtml`, `_Card_Template.cshtml`, `_ProductCard_Template.cshtml`, `_Drawer_Template.cshtml`, `_Modal_Template.cshtml`, `_FileUploader_Template.cshtml`).
- **JS Interactivity Stack (Alpine.js + DevExtreme)**:
  - Use **Alpine.js** for lightweight UI state (toggles, search, dropdowns, drawers) and **DevExtreme (`dxDataGrid`)** via `_DxDataGrid.cshtml` for data grids. Do NOT mix in Bootstrap classes or introduce redundant JS UI libraries.
- **Material Symbols `translate="no"`**:
  - Always include `translate="no"` on Material Symbols elements (e.g., `<span class="material-symbols-outlined" translate="no">...</span>`) so browser translation never corrupts icon ligatures.
- **UI Localization & Translations (`SharedLocalizer` + `.resx`)**:
  - Every time UI is added or updated (labels, headings, buttons, placeholders, badges, empty states, modal/drawer messages, and JS feedback text), always wrap user-facing strings in `@SharedLocalizer["..."]` and **add or update the corresponding translations** in `AdvanceMaker.Web/Resources/SharedResource.th-TH.resx` (and `SharedResource.en-US.resx` when applicable) while keeping valid XML.
- **Edit/View Mode Guard (`IsOnEditMode`)**:
  - Respect `IsOnEditMode` and permission guards when rendering row/card management actions (Add, Edit, Delete, Remove) so actions match the pattern of other views in the same Area.
- **No ViewModels (`*ViewModel`)**:
  - Do NOT create or use `ViewModel` classes to pass data to Views, as they add unnecessary complexity and make code harder to maintain. Use existing Models/Entities directly or follow the standard API data-fetching pattern used by other pages in the project.
- **Read Layout & Template Before Designing**:
  - Before designing, creating, or updating any UI page, **always read `_ViewStart.cshtml`, the active `_Layout*.cshtml`, shared partials (such as Topbar/Sidebar/Header), and the project's CSS/Tailwind theme tokens first**.
  - Check what the main Layout already renders (such as Page Title, Breadcrumb, navigation menus, Topbar action buttons, and user/context info) so the page content integrates seamlessly without overlapping or duplicating elements from the Layout.
- **No Duplicate Buttons or Redundant Data**:
  - **Single Point of Action**: Do not place the same action button in multiple locations on the same page or duplicate buttons already present in the Layout (e.g., Add/Create, Edit, Delete, Save, Refresh, Back appearing simultaneously in the Header, Toolbar, and Card). Each action must have one clear primary placement according to the template.
  - **No Redundant Information**: Do not display the same dataset or heading redundantly across multiple sections of a page, or duplicate information already shown in the Layout (e.g., repeating page titles, statuses, or summary counts visible simultaneously in the same view).
- **Usability-First, Credible, Compact & Responsive Layout**:
  - **Credible & Consistent UX**: Design UIs that look **trustworthy and professional**, easy to use, and intuitive, with a clear visual hierarchy, predictable placement of data groups and action buttons, and **strict consistency with other pages in the system**.
  - **Compact & Balanced Spacing**: Keep spacing and padding **compact and balanced**; avoid excessive whitespace or oversized padding that wastes screen space and feels overly loose.
  - **Responsive Design**: Ensure responsiveness across all screen sizes (Desktop, Tablet, Mobile) using Tailwind responsive utilities (`sm:`, `md:`, `lg:`) so grids, flex containers, toolbars, tables, and drawers resize and stack cleanly without overflow or overlap.
  - **Flat & Clean Container Hierarchy**: Avoid unnecessary nested borders, boxes inside boxes, or multiple wrapper frames. Keep layout hierarchies clean, flat, and direct.
  - **No Colored Side Accent Lines / Stripes**: Strictly NO colored left/side accent borders, vertical accent bars, or inset colored stripes on any card, panel, section, or alert (`border-left`, `border-l-*`, `box-shadow: inset ...`, or gradient accent lines). Use a clean flat surface with a uniform, subtle 1px border on all four sides instead.
  - **Minimalist & Zero Clutter**: Keep the design clean, compact, and easy to scan (Clean, Compact, Low Noise):
    - Remove unnecessary subtitles and descriptive paragraphs beneath headings.
    - Avoid long instructional banners or step-by-step callout strips that clutter the view.
    - Display only high-signal metrics and essential data that are actively used.
- **Template-Aligned Color Palette (White & Blue Brand Standard)**:
  - **Core Theme**: The website strictly uses a **White & Blue** color palette (`#FFFFFF` surfaces, `#F8FAFC` page canvas, `#2563EB` / `#1D4ED8` primary blue accent, `#EFF6FF` / `#DBEAFE` soft blue highlights, and `#E2E8F0` hairline borders).
  - **Primary Actions & Active States**: Use Blue (`bg-blue-600 hover:bg-blue-700 text-white`, `text-blue-600`, `bg-blue-50 text-blue-700`) for primary CTA buttons, active navigation items, active pagination pills, checkboxes, and active filter/sort indicators—avoid dark/black (`slate-900` / `black`) solid fills for primary buttons or active UI states.
  - **Text Neutrals**: Use `#0F172A` (`slate-900`) for primary text, `#475569` (`slate-600`) for secondary text, and `#64748B` (`slate-500`) for muted text.
  - Strictly use the color palette (backgrounds, text, borders, Primary/Secondary buttons, status Badges/Chips/Alerts) **defined by the project's main Template and `_Layout`**. Do not invent new colors or use flashy colors that clash with other pages in the system.
  - Maintain a consistent, cohesive color tone across all pages and components rather than using fragmented, arbitrary colors.
  - **No Left Accent Stripes / Colored / Gradient Lines**: Strictly NO thick colored side stripes, gradient lines, or vertical accent bars on alert/notification cards (`border-l-*`, gradient accent lines, or colored vertical stripes). Use a clean flat card with a consistent, subtle 1px border matching the template on all four sides, or a simple clean icon/dot.
- **UI Consistency & Template Alignment Across Pages**:
  - When creating a new page or updating an existing one, always inspect and compare against other pages in the same Area/Module to maintain visual and behavioral consistency.
  - **Confirming UI Direction with User**: Before implementing UI work, always ask the user first whether to follow the existing template pattern (e.g., Table Grid with Drawer Side Panel) or design an alternative layout.
  - **Table / Grid Template**: Always use the shared table/grid templates (`_DxDataGrid.cshtml`, `_CardGrid.cshtml`, or `_Card_Template.cshtml` / entity card partials) with their standard search toolbar, Column Chooser, badges, Actions column, and Batch Actions, matching the structure and styling of refactored pages in that Area.
  - **Single Table Design**: Design data presentation on a page with **only 1 primary table/grid**; do not split or stack multiple data tables on the same view.
  - **Drawer-First Create / Edit (No Full-Page Create/Edit)**:
    - Always implement **Create and Edit** flows inside a slide-over **Drawer** using the existing shared template `Templates/_Drawer_Template.cshtml` (`DrawerTemplateModel`), rather than navigating to separate full-page `Create`, `New`, or `Edit` views — even if older legacy pages in the same Area still use full-page forms.
    - Extract a Partial Form (`_...Form.cshtml`) or render the form via `BodyPartialName` / `BodyTemplate` inside `_Drawer_Template.cshtml`, and trigger it from the primary header action (`PageHeaderTemplateModel.ActionOnClick`) or row/card Edit actions.
    - When refactoring or redesigning an existing page that uses legacy full-page `Create.cshtml`, `New.cshtml`, or `Edit.cshtml` views, migrate those forms into `_Drawer_Template.cshtml` and remove the obsolete full-page Create/Edit views and routes unless the user explicitly asks to keep them.
    - Any table-based page (`_DxDataGrid.cshtml`) must also include batch actions using the template's table checkboxes when `IsOnEditMode` is active.
  - **Modal-First Existing Item Selection (`_Modal_Template.cshtml`)**:
    - When selecting, picking, or adding **existing items** from a catalog or repository list (e.g., Add Existing / Select Existing), always use a centered **Modal** via the shared template `Templates/_Modal_Template.cshtml` (`ModalTemplateModel`) instead of navigating to a separate full-page picker view or forcing a wide selection table/grid into a Drawer.
    - Render the selection grid or card list (e.g., `_DxDataGrid.cshtml`, `_CardGrid.cshtml`, or a picker partial) via `BodyPartialName` / `BodyTemplate` inside `_Modal_Template.cshtml`, and remove obsolete full-page picker views when refactoring unless explicitly asked to keep them.
- **UI/UX Design Intelligence & Skills Integration**:
  - Whenever designing, improving, or building UI/UX (Frontend Design / Razor Views / CSS / Component Layout), always study and follow the `frontend-design`, `ui-ux-pro-max`, and `unslop` skills.
  - Apply UX/UI principles to elevate usability and layout clarity while strictly preserving the main template's color palette and structure, avoiding AI cliché aesthetics or unnecessary ornamentation.
  - **`unslop` Scope (Polish Mode by Default)**:
    - When using `unslop` on existing AdvanceMaker pages, run in **Polish mode**: fix spacing rhythm (4px grid), alignment, hierarchy, contrast, micro-copy clarity, and AI clutter (glows, hue gradients, emoji labels, redundant badges/subtitles, noisy motion) while **strictly preserving** the `_Layout` color palette, font family, navigation shell, and `_DxDataGrid`/`_Drawer_Template` conventions.
    - Do NOT let `unslop` override the project's existing brand palette, typography, or layout structure, and do NOT generate hero images or `story.html`/video outputs unless explicitly requested by the user (e.g., for a full redesign or standalone landing page).

## 4. Database Migrations & Models
- Do NOT generate EF Core migration files automatically.
- Database migrations and EF Core schema updates will be created and managed manually by the USER. Focus on code, models, repositories, controllers, and views.
- **Explicit `[Table("...")]` & Schema Integrity**: Preserve explicit `[Table("...")]` annotations and existing table/column naming conventions on EF Core models.
- **Strict EF Core Migrations Only**: Never execute raw SQL statements directly against SQL Server to add/alter columns or modify the database schema—not even for testing. All schema changes must go through EF Core Migrations exclusively to prevent schema drift and deployment errors across environments.
