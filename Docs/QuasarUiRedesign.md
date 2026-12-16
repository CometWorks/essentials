# Quasar UI redesign — design notes

Working notes for the redesign of the Essentials Quasar page
(`QuasarPlugin/Essentials.Quasar.Browser`). They record the decisions and the
progress, so the work can be picked up again from here.

## Problem

- Nine top-level tabs (Config, Sim Speed, Automation, Homes, Logs, Migration,
  Commands, Instructions, Status). Several overlapped: Status repeated the summary
  cards, Sim Speed and Automation were split apart, Logs was really "Discord".
- The Config tab showed everything in one scroll: a long hint banner, the toolbar,
  two profile bars, the profile-assignment checkbox, the profile status table and
  then all 13 schema tabs with every section and every option. A side nav jumped
  inside that scroll.
- The header repeated actions (Find servers twice) and showed five summary cards
  above the tabs on every tab.

## Principles

1. **One thing per screen.** A tab shows one task. Anything that is not the task
   moves to a sub tab.
2. **At most three levels:** top tab → sub tab → (Settings only) the group rail.
3. **Short words.** Panel intros are one sentence. No paragraph banners.
4. **Primary action on the right of the panel head**, secondary actions next to it,
   destructive actions red and confirmed.
5. **Unsaved changes are always visible:** a badge on the Settings (and
   Automation) tab and a sticky save bar while the config is dirty.
6. **Nothing is lost:** every feature of the old page is still reachable.

## Information architecture

| Top tab       | Sub tabs                                       | Content (old location)                                          |
|---------------|------------------------------------------------|-----------------------------------------------------------------|
| Overview      | —                                              | Summary cards, status grid, validate (old header cards + Status) |
| Auto Commands | Commands · Countdowns · Sim speed · Live status | autocmd sections, old Sim Speed, old Automation                  |
| Info Commands | —                                              | info-list section                                               |
| Presets       | Cleanup · Blocks                               | presets-cleanup, presets-blocks sections                         |
| Settings      | rail: schema tabs grouped + Profiles           | Every other schema tab (one at a time), Profiles (old Config)    |
| Homes      | Players · Backup · Sync                | Old Homes, split                                                 |
| Discord    | Handlers · Log buffer                  | Old Logs, split                                                  |
| Tools      | Console · Legacy import                | Old Commands + old Migration                                     |
| Help       | —                                      | Old Instructions                                                 |

Default tab: **Overview** (light, fast, tells the admin whether things are ok and
links into the other tabs).

### Settings rail groups

The schema tabs come from `PluginConfig` (`[Tab]`/`[Section]`). The page groups
them by id; an unknown id falls into **Other**, so a new schema tab still shows.

- Server: general, motd, cleanup, pcu, shipfixer, admin
- Players: homes, permissions
- Integrations: discord, migration
- Manage: Profiles (not a schema tab; the profile manager)

A schema tab whose every section has a view of its own (`UiNavigation.SectionViews`:
autocmd, presets, info) is left out of the rail.

### List editing (as in Sens Essentials)

The owner compared the page with the Sens Essentials Quasar plugin: one long scroll of
every auto command, each fully expanded with every step as an 8-field form, was not
usable. `StructuredListEditor` now has three shapes:

- **Master-detail** for a list of named entries (auto commands, presets, info commands,
  Discord handlers): names with a one-line summary (trigger, number of steps) on the
  left, with a filter above 8 entries; the selected entry's form on the right. The
  entry `Id` is under an Advanced fold. Field descriptions are tooltips (an info mark
  on the label); only the trigger's meaning, the chosen days and errors are written out.
- **Table** for small entries (2 to 4 simple fields: conditions, targets, permission rules).
- **Table with More** for steps (nested lists and step sequences): numbered rows with
  the action, the command line and the delay; the arrow at the end of a row opens the
  rest (colour, font, display time, shell script). Reply and message fields are
  multi-line boxes.

Ordering is a drag handle (grip) at the left of a row or a list entry, with a line where
it lands; Alt+Up/Down on the handle moves without a mouse. `essentials.js` sets the
drag data so Firefox starts the drag. The Sim speed sub tab is the same editor with
`OnlyTrigger="SimSpeed"`; Auto Commands › Commands leaves those out and says how many.
A list that is the whole view (`OptionEditor Bare`) has no label of its own, so the view
heading is the only heading.

Colours: `--ess-surface-raised` is the theme's `surface` and `--ess-surface-soft` its
`background-gray`, so the list column, the detail card and table heads differ while
still following the admin's Quasar theme.

### Global search (always visible)

The search box lives in the sticky top bar next to the tabs, on every tab. It
lists settings, list fields, settings pages and tools (`UiNavigation.Search`),
each with its path ("Settings › Server › Ship Fixer › Core"). Enter opens the
best hit, Escape closes the list. A setting hit opens its Settings group,
scrolls to the option and flashes it (`revealElement` in `essentials.js`). The
old per-tab "Search settings" filter is gone.

On a phone the rail turns into a horizontal scroller above the content.

## Ids and selectors (kept stable for the e2e suite)

- Top tabs: `nav.ess-tabs`, `button.ess-tab#ess-tab-<slug>`, `aria-current=page`.
- Sub tabs: `nav.ess-subtabs`, `button.ess-subtab#ess-sub-<tab>-<slug>`,
  `aria-current=page`.
- Settings rail: `nav.ess-config-nav`, `button.ess-config-link#ess-group-<schemaTabId>`
  and `#ess-group-profiles`, `aria-current=page`.
- Panel: `.ess-tab-panel`; config state: `.ess-savebar .ess-state`.
- Global search: `#ess-global-search`, hits are `.ess-search-hit` buttons.
- Options keep `#ess-opt-<Name>` (OptionEditor). The e2e helper `setting()`
  reveals a hidden option by searching for its name.

## Progress

- [x] Inventory of the old page and the e2e helper
- [x] Page markup restructured (top tabs, sub tabs, settings rail, profiles pane)
- [x] Code: tab/sub-tab state, lazy loads, badges, global search
      (`Services/UiNavigation.cs` holds the layout data and the search)
- [x] CSS for top bar, search results, sub tabs, save bar, quick tasks, phone layout
- [x] Browser project builds
- [x] Static design preview: `Docs/ui-preview/index.html` (clickable, sample data),
      screenshots in `Docs/ui-preview/shots/`
- [x] Live preview in Docker: `tests/docker/preview.ps1` (or `preview.sh`) rebuilds
      from the working copy and serves `http://127.0.0.1:8090/essentials-test`
      (`tests/docker/compose.preview.yaml`); verified the new page loads and
      `state.read` answers 200
- [x] Help covers every feature and uses the new locations: topics Homes, Player commands,
      Ship fixer and Admin tools added (`EssentialsInstructions.razor`); the old tab names
      (Config, Commands, Logs, Migration) replaced by Settings › group › tab and the sub tabs
- [x] First-start import detects the source by content and, with both a Sens Essentials and a
      main-branch Essentials config, imports the one saved last (`ConfigImporter.PickBase`);
      tests in `ConfigImportDetectionTests`
- [x] Tools › Legacy import leads with a drop zone (drag and drop or click to pick, Blazor
      `InputFile` stretched over `.ess-dropzone`). The file goes as an upload
      (`import.file.check` / `import.file.apply`, base64 in `ImportFileBody`) and the game
      server imports it from memory (`ConfigImporter.Check/Apply(name, bytes)`); nothing is
      written but the new config. The server path tools moved into a collapsible
      "Use a file already on the game server". Reason: a desktop path never exists on a
      Docker or remote server (the owner's import of `C:\Users\...\Desktop\Essentials.cfg` failed)
- [x] Sens-style list editing: own tabs for Auto Commands, Info Commands and Presets,
      master-detail lists, step tables with More, drag handles, layered theme colours;
      checked live in the Docker preview (drag reorder verified for steps and the list)
- [x] Unit tests for `UiNavigation` (`UiNavigationTests`: tabs, section views, rail, search routing)
- [x] The owner approved the new layout
- [x] e2e page helper + UI tests updated to the new structure (`TABS`, sub tab
      and Settings rail ids, `.ess-savebar .ess-state`, `setting()` reveal via the
      global search, the three clickable summary cards, the master-detail and
      table list shapes)
- [x] README and Docs mention of the UI layout (`README.md`, `Docs/README.md`,
      `Docs/AutoCommands.md`, `tests/docker/README.md`)
- [x] Docker run of the updated e2e suite: the full operation and browser suite, 538 tests
      against Quasar 1.8.15 and Magnetar 2.4.3.16

## Test update (done)

- `tests/e2e/ui/page.py`: `TABS` is the 9 new tabs; `select_tab(tab, sub)` and
  `select_sub(tab, sub)` use `#ess-tab-<slug>` and `#ess-sub-<tab>-<sub>`;
  `select_group(id)` uses `#ess-group-<id>`; `config_state()` reads
  `.ess-savebar .ess-state`; `setting(option)` opens the view through the global
  search (`#ess-global-search`, then the first `.ess-search-hit` that reveals the
  option) and waits for `#ess-opt-<OptionName>`.
- Summary cards live on Overview; only Settings, Pending logs and Central homes
  are buttons. Plugin and World are plain cards.
- "Apply changes" exists once per view (in the save bar); Validate moved to Overview.
- Status tab removed (Overview), Instructions → Help, Logs → Discord,
  Commands + Migration → Tools, Sim Speed → Auto Commands › Sim speed,
  Automation → Auto Commands › Live status.
- `ListEditor` handles both shapes: the master-detail list (`.ess-split-items`,
  the detail card `.ess-split-detail > .ess-list-item`) and the table
  (`.ess-list-table-row`, More fields under `.ess-list-table-more`). It selects
  an entry before reading its fields; reorder is `.ess-drag-handle` (the move
  up/down buttons are gone).
- The `Sim speed` view is the same master-detail editor with
  `OnlyTrigger="SimSpeed"`: it shows the shared fields (including the trigger
  and steps) and filters the list. The old `SimSpeedEditor` component is gone;
  `SimSpeedView` keeps the list filter, the new-event defaults and the
  formatting helpers the unit tests cover.
