# SaksApp - Specification

## Overview

SaksApp is a case management system for board meetings. It enables users to manage cases, schedule them on meeting agendas, generate meeting documents (PDFs), and track the history of decisions and follow-ups.

## User interface

Language is Norwegian Bokmål.

Layouts must work both on phone and desktop.

## Core Concepts

### Case (Sak)
A case represents an item to be discussed or decided upon. A case has:
- **CaseNumber** - Unique identifier (auto-incrementing)
- **Title** - Brief title of the case
- **Description** - Full description/details of the case
- **Theme** - Optional theme/category
- **Priority** - Priority level (1=lowest, 2, 3=highest)
- **Status** - Open or Closed
- **Assignee** - User responsible for the case
- **Tidsfrist** - Deadline (date and/or text)

### Meeting (Møte)
A meeting where cases are discussed. A meeting has:
- **MeetingDate** - Date of the meeting
- **MeetingTime** - Time of day the meeting starts (optional; meetings are normally planned with both a date and a time)
- **Year** - Year (derived from MeetingDate)
- **YearSequenceNumber** - Sequence number within the year (e.g., 1st meeting, 2nd meeting)
- **Location** - Physical or virtual location

### Agenda Item (Sak på møtet)
A case scheduled for a specific meeting. An agenda item has:
- **AgendaOrder** - Order within the meeting
- **AgendaTextSnapshot** - Text snapshot of the case's agenda text at time of scheduling
- **TidsfristOverride** - Optional override of the case's default tidsfrist

## Layouts

Visual layouts and wireframes are documented in [LAYOUTS.md](./LAYOUTS.md).

## User Functions

### Home Page
- The home page (`/`) displays a rendered Markdown document explaining how the app works.
- The content lives in `SaksAppWeb/Content/home.md` — editable without redeploying.
- Rendering: the controller reads `home.md` at request time, converts it to HTML via **Markdig**, and passes it to the view as an `HtmlString`.
- The page is accessible to unauthenticated users (no `[Authorize]` required).
- The view renders the HTML inside the standard layout with no additional chrome.

### Authentication
- Users log in via ASP.NET Identity
- Password reset via email
- Role-based access (all authenticated users have similar access)

### Case Management

**List Cases**
- View all open cases (default view)
- Option to include closed cases
- Displayed columns: CaseNumber, Title, Theme, Priority, Status, Assignee, Tidsfrist
- Click to open case details

**Create Case**
- Form to create new case with: Title, Description, Theme, Priority, Assignee
- Auto-assigns next available CaseNumber

**Edit Case**
- Modify any case field
- Track changes in audit log

**View Case Details**
- Full case information
- Chronological timeline of all events linked to the case:
  - Case events (general/avvik/tiltak/legacy comment) with category badge and author
  - Meeting minutes entries with outcome, referat, vedtak, oppfølging
  - Each event shows badges for other cases the event is linked to (with links)
- Attachment list per event; upload/remove attachments on editable events

**Add Case Event**
- Form with category selector: Generelt (default), Avvik, Tiltak
- Free text content
- Created event is linked to the current case via CaseEventCase

**Edit/Delete Case Event**
- Available for general/avvik/tiltak events (and legacy comment)
- Accessible from the case timeline

**Add Attachment**
- Upload files (max 10MB) to any editable case event
- Files stored in database
- **Only PDF and image content types are accepted.** Enforced at upload time on every path that
  creates an attachment (`CasesController.IsAllowedContentType`, reused by the meeting and
  Hendelseslogg upload actions); signed minutes must specifically be a PDF.
- This is an invariant the PDF generators depend on: the agenda and minutes embed attachments by
  appending PDF pages or drawing images, so any other type would be listed in the attachment index
  without appearing in the document. Relaxing the accepted types requires handling them there
  first.
- **An unreadable attachment must not break the agenda or minutes PDF.** A PDF or image that
  passes the type check can still fail to parse (corrupt file, password-protected PDF, format
  the PDF library does not support). In that case the attachment keeps its cover page — so the
  attachment index and its page numbers stay correct — and the cover page carries a fixed
  Norwegian note that the file could not be inserted and that the original is in the case. None
  of the attachment's pages are included (no half-copied attachments). The exception text is
  **not** printed in the document; it is logged as a warning with the file name and attachment
  number. Only failures while parsing the attachment are handled this way; other errors still
  fail the export.

### Meeting Management

**List Meetings**
- View all meetings, sorted by date (newest first)
- Displayed columns: Date (with time when set), Year/Sequence, Location

**Create Meeting**
- Form with: MeetingDate, MeetingTime, YearSequenceNumber, Location

**Edit Meeting**
- Modify meeting date, meeting time, sequence number, and location

**Meeting Details / Agenda**
- View meeting with its agenda (scheduled cases)
- Add cases to agenda from list of open cases
- Reorder agenda items (move up/down)
- Edit agenda item (agenda text snapshot, tidsfrist override)
- Remove case from agenda
- Download agenda PDF
- Download assignee reminder PDF

**Saker med utvikling siden forrige møte**
- On Meeting Details, next to the add-case form, a panel lists the open cases that are not yet on the agenda but have had events since the previous meeting, so none are missed when the agenda is put together.
- Baseline: the latest non-deleted meeting that starts before this one (`MeetingDate` + `MeetingTime`; a missing time counts as end of day, as in the agenda PDF). If there is no earlier meeting the panel is omitted.
- Window: events created after the baseline and up to this meeting's start — the same boundaries as the agenda PDF window, computed by one shared helper (`MeetingBoundary`) so the two cannot drift.
- Counted: case-level events only (`CaseEventCategories.CaseLevel`), linked to the case and not deleted. Agenda anchors (category `meeting`) are not development and are excluded.
- Each row shows case number and title, the number of new events, the date of the latest one, and badges for avvik/tiltak among them, with a «Legg til» button that adds the case to the agenda.
- The add-case dropdown groups cases with development first («Med utvikling siden forrige møte»), then the other open cases.
- Closed cases are not listed. Informational only: nothing is added automatically.

**Meeting Minutes**
- Record meeting outcomes per agenda item
- Fields: OfficialNotes, DecisionText, FollowUpText
- Upload attachments to minutes
- Mark outcome: Fortsetter, Avsluttet, Utsatt, Orientering, Diskusjon
  - **Diskusjon** — item was discussed with no decision intended; no follow-up action expected
- Download minutes PDF

**Utvikling siden innkallingen**
- In the minutes view, each agenda item shows a read-only section «Utvikling siden innkallingen» listing CaseEvents on the case that occurred after the last agenda PDF was generated (`Meeting.AgendaPdfGeneratedAt`) and up to and including the meeting date.
- If `AgendaPdfGeneratedAt` is null (agenda PDF was never generated), this section is omitted.
- Events that occur after the meeting date belong to the next meeting and are not shown.
- The section is informational only — no editing, no outcome fields.
- If any event has attachments, each attachment is shown as a link opening in a new tab (`target="_blank"`), so the minutes writer can reference the document without losing their place.

### Eventuelt (Extra Items)
- Cases can be marked as "Eventuelt" (extra items)
- Eventuelt cases appear in meeting minutes but not in the agenda PDF
- They are full cases, just with special status

### CaseEvent (Unified Event System)

CaseEvent is the unified model replacing CaseComment, MeetingMinutesCaseEntry, and the proposed BoardEvent.

**Structure:**
- **CaseEvent** - The core event entity
  - `CreatedAt` - Timestamp
  - `Content` - Text content
  - `Category` - Event category: `general`, `avvik`, `tiltak`, `meeting`, `whatsapp`
    - `general` — standard note or observation, the default for case-level events
    - `avvik` — deviation (HMS)
    - `tiltak` — measure/corrective action
    - `meeting` — entry linked to a meeting agenda item (set automatically)
    - `whatsapp` — ingested from WhatsApp bot (future)
    - `comment` — **legacy only**, migrated from old CaseComment table; displayed as "Generelt"
  - `Attachments` - Associated files

- **CaseEventCase** - Many-to-many: a CaseEvent can be linked to multiple cases
  - An event created from a case is linked to that case
  - An event from Hendelseslogg linked to one or more case numbers is linked to those cases
  - The two are equivalent — linking an event to a case from Hendelseslogg is the same as creating it from the case

- **MeetingEventLink** - Links CaseEvents to meetings with meeting-specific metadata
  - `MeetingId` - The meeting this event is associated with
  - `CaseEventId` - The linked event
  - `AgendaOrder` - Index of the case in the meeting agenda
  - `OfficialNotes` - Referat (meeting minutes notes)
  - `DecisionText` - Vedtak (decision)
  - `FollowUpText` - Oppfølging (follow-up)
  - `IsEventuelt` - Whether this is an Eventuelt item (no CaseEventCase link)

**Category rules:**
- Events created from a case view default to `general`; user can choose `avvik`, `tiltak`, or `general`
- Events created from Hendelseslogg can be `avvik`, `tiltak`, or `general`
- `meeting` is set automatically when a CaseEvent is created via MeetingEventLink
- `comment` is a legacy category treated as `general` in display; no new events are created with this category

**Multi-case linking:**
- A CaseEvent can be linked to multiple cases simultaneously
- When viewing a case timeline, events linked to other cases show badges for those other cases (with links)
- Linking from Hendelseslogg (by case number) and from the case view are functionally equivalent

**Attachments:**
- All event categories support file attachments
- Attachments can be uploaded and removed from the case timeline view for any event the user can edit
- Editable categories: `general`, `avvik`, `tiltak` (and legacy `comment`)

**Notes:**
- A CaseEvent has a single timestamp and cannot appear in multiple meetings
- Meeting-specific outcomes (referat, vedtak, oppfølging) are stored on MeetingEventLink, not on CaseEvent
- MeetingMinutes remains separate for meeting header information (date, approval status)

**Migration:**
- CaseComment → CaseEvent (Category = "comment", legacy)
- MeetingMinutesCaseEntry → CaseEvent (Category = "meeting") linked via MeetingEventLink

### WhatsApp Integration

A bot is added to one or more WhatsApp groups. Incoming messages are ingested and stored as CaseEvents.

**Message ingestion rules:**

- Each text message creates a new CaseEvent with `Category = "whatsapp"`.
- Attached images and files (media messages) are stored as Attachments on the most recent CaseEvent from the same sender in the same group, provided it was created within the configured grouping window.
- If no such event exists yet in the window, a new CaseEvent is created (with empty content) to host the attachment.
- **Grouping window** (default: 5 minutes, configurable per group): consecutive messages and media from the same sender within the window are merged into the same CaseEvent. Each subsequent message's text is appended (newline-separated) and each media item is added as an attachment.
- The CaseEvent timestamp is the time of the **first** message in the group.

**Case linking:**

- Any message containing `#<number>` (e.g. `#46`) causes the resulting CaseEvent to be linked to that case via `CaseEventCase`. Multiple hashtags in one message link to multiple cases.
- The raw hashtag text is preserved in the CaseEvent content.

**Configuration:**

- Grouping window duration (minutes) — per group or global default (2 min).
- Which groups the bot is active in is controlled by the group's WhatsApp ID being present in the bot configuration.

**Data model:**

- CaseEvent: `Source = "whatsapp"`, `SourceGroupId = <WhatsApp group JID>`, `SourceSenderId = <sender JID>`
- Existing Attachment model is reused; `UploadedByUserId` is set to a system user or left null for bot-ingested files.

**Technical approach:**

- WhatsApp connectivity via **whatsmeow** (Go library) or **Baileys** (Node.js), running as a sidecar process.
- Sidecar calls an internal HTTP endpoint on SaksAppWeb (`POST /api/whatsapp/ingest`) with a JSON payload.
- The ingest endpoint is authenticated with a shared secret (configurable).
- Ingest endpoint logic:
  1. Look up or create the grouping buffer (keyed by group + sender + open window).
  2. Append text / attach media.
  3. Flush buffer to CaseEvent + Attachments when window expires (background timer) or when a new message arrives outside the window.

**UI:**

- CaseEvents with `Source = "whatsapp"` are displayed in the case timeline with a WhatsApp icon and the sender's display name (mapped from `SourceSenderId` via a configurable name map or left as phone number).
- No separate admin UI for bot management in initial version; configuration is in appsettings.

### HMS Deviation and Measures Log

**Overview**
- Dedicated view for deviations and measures (Helse, Miljø, Sikkerhet)
- Shows all events categorized as deviations and measures
- Can reference related cases
- Typically does not include meetings (decisions not made there)
- **Hendelser record what has happened.** Planned work is never registered as an `avvik`/`tiltak`
  event; plans belong in the Vedlikeholdsplan (see below). A `tiltak` event is created when a measure
  has actually been carried out (or is under way), so the habit of registering tiltak as they happen
  is what makes the avvik–tiltak pairing complete.

**Avvik–Tiltak linking**
- An `avvik` event can be linked to the `tiltak` event(s) that address it, and a `tiltak` may
  address more than one `avvik` — many-to-many, via a `CaseEventRelation` join
- The relation is between CaseEvents and is independent of which cases each event is linked to
- Both the HMS view and the case timeline show the linked counterpart(s), with links
- A link is one pair (avvik, tiltak) with a fixed direction, so it is visible from both ends by
  construction; there is no separate "reverse" link to maintain
- Only avvik↔tiltak pairs are supported. Relations between two avvik (or two tiltak) are expressed
  by linking both events to the same case(s), not by a direct event–event relation
- Closing an `avvik` that has no linked `tiltak` shows a non-blocking reminder to register the
  measure that solved it
- An event that is part of a pair cannot change kind (avvik ↔ tiltak ↔ general) until its links are
  removed, so a pair is always one avvik and one tiltak
- Every save keeps status consistent, whichever screen it comes from: an `avvik` without a status is
  `Open`; an event that is not an `avvik` carries no status or closing data

**Avvik status**
- An `avvik` has a status: `Open` (more work remains) or `Closed` (completely solved), recorded as
  `Status`, `ClosedAt` (nullable) and `ClosedByUserId`
- `IsRecurring` flag on `avvik` (independent of status): more work remains **and** the problem is
  expected to recur, typically equipment needing periodic maintenance or replacement. The flag is a
  prompt for follow-up in Årshjul and/or repeating entries in the Vedlikeholdsplan
- Mapping from the review spreadsheet's "Fullstendig løst": `Ja` → Closed; `Nei` → Open;
  `Gjentagende` → Open + `IsRecurring`; `I/R` (ikke relevant) → not applicable, used on `tiltak`
- `ClosedAt` is **required** to close an `avvik`, even when it is a best-effort date: follow-up and
  planning rest on it. A best-effort date is flagged (`ClosedAtIsEstimate`) so it can be firmed up
  later; the flag is cleared when someone confirms the date
- Closing is explicit. Linking a `tiltak` does **not** close the `avvik` — a measure is often
  registered while the deviation is still open
- The HMS view filters by status and defaults to showing open `avvik`
- Status applies only to `avvik`; `tiltak` events have no status of their own
- Event log, avvik view: status buttons **Åpne** (default), **Lukkede** and **Alle**; any other value
  falls back to open. The other views (all events, tiltak, generelt) have no status filter

**Proposed solutions**
- `avvik` have an optional free-text field `ProposedSolutions` ("Løsninger som bør vurderes"):
  ideas, not commitments. Concrete plans go to the Vedlikeholdsplan, not to a Hendelse

**Classification (Område, Anlegg, Kategori)**
- Every `avvik` and `tiltak` can be classified along three dimensions: **Område** (where),
  **Anlegg** (what facility/system) and **Kategori** (what kind of incident)
- Each dimension is a **set** of values: zero or more per event, order not significant
- Values come from fixed, admin-managed lists. Each value has a stable ID, so renaming or fixing a
  spelling never changes the data on events; values in use are deactivated, not deleted
- Admins can add, rename, reorder and deactivate values; non-admins can only pick from active values
- Exports (CSV, Excel) show value names; the CSV also carries the value IDs
- **Område is a tree** (folders): a value can sit inside another value, to any depth, for example
  Fellesarealer › Kjeller › Boder. Anlegg and Kategori stay flat lists
  - Picking a folder means "all of it": the event or plan item is tagged with the folder itself, so
    rooms added to the folder later are covered without re-tagging. Individual areas can be picked as
    before, and several values can be combined
  - A tag matches a filter along the tree: a filter on a folder also finds items tagged with anything
    inside it, and a filter on an area also finds items tagged with a folder that contains it
  - Admins can add a value at the top or inside a folder, rename it, move it (with everything inside)
    to another folder, reorder and deactivate it. A value cannot be moved into itself or into its own
    contents. Names stay unique within the whole Område list (ignoring case), so a name identifies one
    place and imports can match on it
  - Replaces the earlier flat macro value **Fellesareal (alt!)** ("all common areas"): data tagged
    with it is moved to the Fellesarealer folder when the folders are introduced
  - The initial tree (seeded by the migration; admins change it from then on): Fellesarealer › Kjeller,
    Loft, Portrom, Oppganger › Trapperom, Bakgård › Søppelskur, Sykkelskur, Vaktmesterbod; Bygningen utvendig › Tak,
    Fasade (not a place one can be in); Leiligheter › Balkonger (the andelseier's responsibility);
    Fortau; Eksternt
  - The event log and the plan table have an Område filter that matches along the tree, as above
  - Imports read the old names **Fellesareal** and **Fellesareal (alt!)** as the Fellesarealer folder
  - The plan's cost chart colours each item by the top-level folder of its first Område (by name)
  - Deeper levels (individual rooms, stairwells A and B and so on) are added by admins when needed;
    the structure is data, not fixed in the application

**Import of review spreadsheet (one-time)**
- Imports the classification, proposed solutions, status and avvik–tiltak pairing added in a
  spreadsheet review of the CSV export, matched on event `Id`
- Pairing cell: `,`-separated event Ids. Each pair is stored once, whichever end it was written on
  (so one-way entries become two-way); pairs that are not avvik↔tiltak are skipped and reported
- Multi-value cells are parsed as sets; unknown values are reported, not silently created
- A row with status `Ja` (Closed) and no closing date is reported as blocking: a best-effort date
  must be supplied in the file, and it is imported with `ClosedAtIsEstimate` set
- Preview/dry-run first, with a report of rows changed, skipped and unrecognised
- The working file is never stored in the repository
- Where: admin-only page `/ReviewImport`, linked from the Lister page. Upload an `.xlsx` (max 10 MB,
  sheet name defaults to `1 Avviksregister`), read the dry-run report, then apply. The upload is held in
  memory for 30 minutes between the two steps and never written to disk
- Columns are found by header text, not position (the status header's spelling mistake in the reviewers'
  file is tolerated). A missing column stops the import
- Rows: the event must exist and be avvik or tiltak. Type mismatches between sheet and app are warned
  about and the app's type wins. Duplicate Ids in the sheet block. Tiltak have no status and no proposed
  solutions: those cells are ignored with a warning
- Status cell: `Ja` → closed (date required; the optional column «Løst er ca. dato» = `Ja` marks it as an estimate,
  and without that column every closing date is treated as an estimate; a date before the event was registered is warned about), `Nei` → open, `Gjentagende` → open
  and recurring, `I/R` (not relevant) → status unchanged. A closing date that is only a year or a month is
  read as the first day and the report says so
- Classification: a dimension is replaced only when the sheet names at least one known value for it, so
  an empty cell never clears existing classification. Names are matched ignoring case. Unknown names are
  listed; an admin can tick the ones to create in the list, the rest are left unset
- Apply re-plans against the current data and runs in one transaction; nothing is applied while anything
  blocks. Running it again is harmless (no duplicate pairs or classifications)

**Risk register (future)**
- Risks are anticipated avvik, assessed by probability × consequence → severity. Each risk has
  exactly **one** Kategori. Follow-up is planned tiltak, which belong in the Vedlikeholdsplan.
  See "Risk register details" below
- Known avvik are handled in the avvik/tiltak register and are not repeated in the risk register.
  Both registers use the same Kategori list, so the open avvik relevant to a risk can be found by
  category
- Why one Kategori: the assessment depends on the kind of harm. When one cause can lead to
  different kinds of harm, register one risk per kind, each with its own probability,
  consequence and measures. Combining them gives a score that fits neither
- Comes right after the first Vedlikeholdsplan screens. First version: a basic table view and a
  detail/edit view. The Vedlikeholdsplan's risk references become links to these records (a plan
  item links to zero or more risks)
- Worked example (also for the in-app help): a dehumidifier in a basement can fail in two ways.
  (1) It stops removing moisture: humidity rises, which can damage the building and at worst
  cause mould that is harmful to health. Kategori *Sopp og fukt*, high consequence; measures are
  regular filter changes and humidity monitoring. (2) It runs noisily: residents above are
  disturbed, for instance at night. Kategori *Støyforurensning*, lower consequence; measures are
  a timer and checking with the residents affected. These are two risks, not one

**Risk register details**
- Page `/Risk` (menu: Risikoregister): table on the left, detail panel folding in from the right (like the
  Vedlikeholdsplan). Filters: free-text search, Kategori, Område (matches along the tree), Status. Default
  order is highest score first, then ID. The page carries a collapsible help text with the dehumidifier
  example above
- A risk has: ID (`R-nnn`, imported as is; new risks get the next number), Hendelse/risiko (title),
  **one** Kategori (the shared Kategori list), one or more Område (tree), Anlegg (one or more from the Anlegg
  list, ticked in the form and stored as the names joined by commas; names already on a risk that are not in the
  list are kept and marked until unticked, and the importer still takes the sheet text as is), Eksisterende barrierer/tiltak, Dokumentasjon, Sannsynlighet 1–3 (3 = high), Konsekvens 1–3
  (3 = life and health or major damage), Tiltak som skal vurderes, Ansvarlig (text), Frist (date),
  Status (Åpen, Pågår, Lukket), Kilde/henvisning, Sist vurdert (date), Kommentar
- Risikoscore = Sannsynlighet × Konsekvens (empty = "Ikke vurdert" until both are set). Prioritet is
  derived from the score: 6 or more Høy, 3 or more Middels, otherwise Lav. Neither is stored or edited
- Any approved user can create and edit risks; only an admin can delete one (soft delete)
- Links: a plan item links to zero or more risks. The plan's `Risiko-ref` text (`R-001, R-014`) is kept
  and, for every code that exists in the register, also stored as a link. Imports of either side re-link,
  so the order of the two imports does not matter. Links show in the plan item's detail panel and in the
  risk's detail panel
- Import of the register (one-time): admin-only `/RiskImport`, sheet `2 Risiko` of the internal-control
  workbook, columns found by header text, dry run first, same rules as the other imports (in memory only,
  one transaction, existing IDs left alone unless overwrite is chosen). Unknown Kategori and Område
  names are listed and only created if ticked. Score and Prioritet in the sheet are ignored (derived);
  the review columns `Endring (forslag)` and `Begrunnelse (forslag)` are ignored, except that a
  merge note (`Slås sammen med R-nnn`) is reported as a warning. Sannsynlighet/Konsekvens outside 1–3
  are reported and left empty

**Vedlikeholdsplan**
- A year-based maintenance plan of **plan items**: a separate record type, never a `CaseEvent`
  (hendelser record what has happened; plans do not). Each item is one planned measure, possibly
  recurring. See the GitHub issue. After the first import has been verified, the app is the
  authoritative source and the spreadsheet is retired

*Fields of a plan item*
- `ID`: stable display ID, imported as is (`V-001`…), new items get the next number
- `Område`: **one or more** values from the Område tree (folders allowed), as for avvik/tiltak. The
  earlier hypothesis that an item has a single Område was disproved: some items cover several areas
  (for example fire-sealing checks in basement and attic). `Anlegg`: a single value from the Anlegg list
- `Tiltak` (text), `Tiltakstype` (fixed list), `Utføres av` (fixed list: Leverandør, Styret,
  Dugnad vår, Dugnad høst, Andelseier), `Prioritet` 1–4 (4 = law or life/health safety, 3 = prevents
  damage to the building, 2 = preventive/economic, 1 = comfort), `Foreslått leverandør` (text),
  `Kommentar`
- `Sist utført` (year), `Intervall` and `Neste år` (year). Where `Sist utført` and `Intervall` are
  known, `Neste år` is their sum but never earlier than the next plan year; otherwise it is entered
  by hand. Intervals shorter than a year are entered and **shown in weeks or months**, not as
  decimals
- `Kostnad per gang` in thousand kr, with `Kostnadsgrunnlag` (fixed list) and the **price year** it
  is stated in. Prices are the prices of the latest plan revision; the plan is revised once a year
  (Årshjul), and the price year is recorded on the plan, so a revision can restate all costs
- `Må utføres etter`: other plan items this one depends on (dependency)
- Links: avvik events and tiltak events behind the item (many-to-many, visible from both ends), risks
  (once the risk register exists), cases, attachments
- `Mulig allerede dekket av` is import-only: used while importing to merge items, not stored

*Trigger* is a **fixed list**, because each value needs its own handling later (Årshjul, calendar):
- `Årshjul: Fast`: has a fixed date or phase in the Årshjul (Årshjul to come into the app)
- `Årshjul: Sjekk av vedlikeholdsplan`: the plan review itself is the trigger; the work is started
  when the plan is reviewed at its set time of the year
- `Fordeles styremøte i januar`: ad-hoc, for the start-up phase of the revised plan; mostly one-off
  and light work
- `Dugnad 2027`: one of the 2027 dugnads, spring or autumn (overlaps with `Utføres av`). These items
  are planned in detail now, for this year's dugnad. Items for dugnads in later years are not:
  they are revisited and planned in detail when that year arrives
- `Under arbeid`: already triggered before the plan was made (the work is under way or ordered);
  who is doing it goes in the comment
- `Initiert av utfører`: the party doing the work starts it, for instance under a service agreement or
  when the municipality initiates it; the board does not set the date
- `Ved behov`: maintenance for which there is no data on when it is needed, such as areas exposed to
  vandalism (locks, for instance); done when a need shows up
- `Kosteplan`: the cyclic plan that divides responsibility for cleaning the entry area among the residents
- Empty Trigger means not yet decided (TBD) and is shown as such
- Import rules: `Utgår` items are not imported; `Duplikat?` items are held back for review (the
  comment explains the suspected duplicate)
- Later link-ups: Årshjul, Google Calendar

*Screens (first version)*
- **Table**: ID, Område, Anlegg, Tiltak, Tiltakstype, Utføres av, Trigger, Sist utført, Intervall,
  Neste år, Kostnad per gang. Items without a cost stay in the table
- **Detail**: opens from the right with the table still visible; shows every field and the links
- **Year-by-year cost**: stacked bar per year, one segment per item, the table fields on hover.
  Cost in year Y: `Kostnad per gang` when Y ≥ `Neste år` and (Y − `Neste år`) is a multiple of
  `Intervall`; a single occurrence when there is no interval; an interval under one year gives
  cost ÷ interval every year from `Neste år`. `Andelseier` items cost the co-op nothing and are
  excluded; items **without a cost are left out of the chart only**. Cash, fund and loans come in
  a later iteration

*Editing plan items*
- Any approved user can edit a plan item from a "Rediger" button in the detail panel (same pattern as the risk
  register); the ID cannot be changed. Creating and deleting plan items is not part of this step.
- Editable: Tiltak, Område (tree, one or more), Anlegg (a dropdown of the Anlegg list; a value already on the item that
  is not in the list is kept and marked until changed), Tiltakstype, Utføres av and Trigger (the fixed lists; a
  value already on the item that is not in the list is kept and shown until changed), Prioritet 1–4, Foreslått
  leverandør, Sist utført, Intervall (count + unit), Neste år, Kostnad per gang, Kostnadsgrunnlag, Risiko-ref,
  Må utføres etter (plan IDs, comma separated; unknown IDs, the item itself and duplicates are rejected) and
  Kommentar.
- Saving a Risiko-ref re-links plan items to risks (links are only added, never removed, as in the imports).
  Avvik/tiltak links are not edited here; they are managed from the event's own page.
- A blank Neste år is computed from Sist utført + Intervall (never earlier than the next plan year) when both
  are known, as in the import; otherwise it stays blank and the item is left out of the cost chart.
- The detail panel stays in view while the table scrolls, and its X hides it.
- Område pickers (events, plan items, risks): ticking a folder shows everything under it as implicitly ticked (ticked,
  greyed out, not submitted, tooltip names the folder); a folder that is not ticked but has ticked descendants shows
  the indeterminate dash. Unticking the folder restores the descendants' own state.

*Import of the plan workbook (one-time)*
- Admin-only page `/PlanImport`, linked from the Lister page. Upload an `.xlsx` (max 10 MB, sheet
  `Vedlikeholdsplan`), read the dry-run report, then apply. The upload is held in memory for 30 minutes
  and never written to disk. Columns are found by header text
- Rules: `Utgår` rows are not imported and `Duplikat?` rows are held back. An empty Trigger means not
  yet decided; a Trigger outside the fixed list is left empty and its text is put first in Kommentar.
  `Utføres av` is matched to the fixed list ignoring case and parentheses (`Dugnad (vår)` → `Dugnad vår`)
- `Område` cells are sets (comma-separated names); the old names `Fellesareal` and `Fellesareal (alt!)`
  mean the Fellesarealer folder. Unknown names are listed and only created if an admin ticks them
- Intervals are stated in years in the sheet: whole years stay years, 0.25 becomes 3 months, other
  fractions months or weeks. `Neste år` is imported as written (`2028?` is read as 2028 and reported);
  where it is empty and `Sist utført` and the interval are known, it is computed (never earlier than
  the next plan year)
- The price year is read from the cost column's header (for example "tusen kr, 2026") and stored on the
  plan; a different price year than the plan already has blocks the import
- `Må utføres etter` becomes dependencies. `Avvik-ref` (event Ids) becomes links to avvik/tiltak events,
  shown in the plan item's detail panel and on the event's edit page; Ids that are not avvik or tiltak
  are reported and skipped. `Mulig allerede dekket av`, `Historikk` and the documentation references
  are not imported
- Plan IDs that already exist are left alone unless the admin chooses to overwrite them. Apply re-plans
  against the current data and runs in one transaction; nothing is applied while anything blocks

*Documentation and archive*
- The text-only index of the full scanned archive (OCR text, file name, year, document type) is
  imported and searchable; the archive documents themselves stay outside the app for now because of
  disk space. Links to the Google archive come later, with Google sign-in
- Findings from the archive are recorded per document (file, page, amount, readability, checked
  by) and attach to the plan items and documentation gaps they concern
- Working files with real data are never stored in the repository

**Excel export**
- The HMS view offers "Eksporter til Excel", producing an `.xlsx` of the currently filtered set
  (with no filter applied, that is every `avvik` and `tiltak`)
- One row per event, columns: Type (Avvik/Tiltak), Dato, Innhold, Saksnumre, Status, Lukket dato,
  Koblede tiltak/avvik, Registrert av
- Generated server-side; no external service involved

**CSV export of avvik and tiltak (full dump)**
- Hendelseslogg offers "Eksporter avvik/tiltak (CSV)", a complete dump of every `avvik` and `tiltak`
  event, independent of the list filter. Purpose: offline review in a spreadsheet (pairing tiltak
  with avvik, planning the maintenance plan) before the app supports that workflow natively.
  Separate from the HMS Excel export above.
- One row per event, every column of `CaseEvent` including internal IDs: `Id`, `Category`,
  `CreatedAt`, `CreatedByUserId`, `Content`, `Source`, `SourceGroupId`, `SourceSenderId`,
  `IsDeleted`, `DeletedAt`, `DeletedByUserId`
- Derived columns: `CreatedByName` (display name), `CaseIds`, `CaseNumbers`, `CaseTitles`
  (links to cases, `|`-separated, same order), `AttachmentIds`, `AttachmentFileNames`,
  `AttachmentContentTypes`, `AttachmentSizes` (metadata only — attachment bytes are never exported)
- Soft-deleted events (and links) are included and marked via `IsDeleted`, so nothing is hidden
  from the review; soft-deleted case links and attachments are omitted from the derived columns
- Format: UTF-8 with BOM, `;` as delimiter (Norwegian Excel default), RFC 4180 quoting (multi-line
  content is quoted), header row, ISO 8601 timestamps, rows ordered by `Id`
- Cells beginning with `=`, `+`, `-`, `@` are prefixed with `'` to prevent spreadsheet formula injection
  (does not apply to numeric columns)
- Authenticated users only; file name `avvik-tiltak-YYYY-MM-DD.csv`
- Status, classification and pairing columns, appended after the attachment columns: `Status`
  (`open`/`closed`, empty for tiltak), `ClosedAt` (`yyyy-MM-dd`), `ClosedAtIsEstimate`, `ClosedByUserId`,
  `IsRecurring`, `ProposedSolutions`, `AreaNames`/`AreaIds`, `FacilityNames`/`FacilityIds` and
  `ClassCategoryNames`/`ClassCategoryIds` (the Kategori classification, named so it is not confused with
  the event `Category`), and `LinkedEventIds`. Names and IDs are `|`-separated like the other list
  columns, in the order of the admin list; `LinkedEventIds` is `,`-separated ascending, the same format as
  the pairing cell of the review spreadsheet. Links to soft-deleted events are kept, as for the other
  soft-deleted data

### PDF Generation

**Unified visual style**

Compact. Use font sizes, styles, and spacing to visually distinguish different sections and speed up visual search.

**Layouts**: See [LAYOUTS.md](./LAYOUTS.md) for detailed visual mockups and specifications.

**PDF typography** (agenda and minutes; source: typography review 2026-11-01)
- One size per heading level, never larger than its parent: document title 16 pt Bold, section
  ("Agenda", "Vedlegg") 12 pt Bold, agenda item title 11 pt Bold, every sub-label under an item
  (`Forrige møte`, `Status:`, `Vedtak:`, `Oppfølging:`, `Tidsfrist:`, `Til møtet:`,
  `Historikk siden forrige møte:`) 10 pt Bold. Body 10 pt Regular.
- **Keep with next**: a heading or sub-label is never the last line on a page; it moves to the
  next page together with at least two lines of what follows. A body line ending in `:` (a
  user-written label such as `Plan:`) gets the same treatment.
- **Dates** in generated text use `dd.MM.yyyy` — meeting dates, tidsfrist dates and history
  entry dates alike. History entry dates are shown in the app time zone (`App:TimeZone`), not UTC.
  User-typed text is not rewritten.
- **History entries**: `<date> [badge] <text>` — date and text in italic, badge only for
  avvik/tiltak, no colon after the date in either case. The first line fills the available width
  (measured, not a fixed character count); following lines wrap with a hanging indent.
- **Hanging indent** for user-written list lines: a paragraph starting with `1.`, `1)`, `-`,
  `*` or `•` wraps its continuation lines under the text, not under the marker.
- **Unsupported characters**: the embedded font (Liberation Sans) has no emoji. Emoji and other
  pictographs (characters outside the Basic Multilingual Plane, U+2600–U+27BF, variation
  selectors, zero-width joiner) are removed before drawing rather than rendered as blanks.
- **Attachment numbering**: an attachment is identified by its label (`Vedlegg 2.1`) everywhere
  — in text references, the attachment index and the attachment's caption page. The sequential
  number is internal only.
- **Attachment index**: `Vedlegg <label>: <file name>` on the left, the start page as `s. <n>`
  right-aligned at the right margin. A file name too long for the line is shortened with `…`.
- **Attachment caption**: identical for PDF and image attachments — `Vedlegg <label>` in 12 pt
  Bold, file name below in 14 pt Bold, wrapped to the page width (breaking inside a word only when
  the word alone is wider than the line).
- Not in scope for the generator: spelling and wording in user-entered text, and anything inside
  embedded third-party documents.

**Vedleggsdeduplisering**
- If the same attachment (by ID) is referenced by multiple agenda items, it must appear only once in the agenda PDF and once in the minutes PDF.
- Preferred placement: list it under the first agenda item that references it; subsequent items show a cross-reference note.

**Agenda PDF**
- For each agenda item: Title, CaseNumber, Assignee
- Case description (in italics)
- Agenda text snapshot, under the sub-label `Til møtet:`, only if different from the description.
  Shown **once** — it was previously also printed as an unlabeled paragraph under the description.
- Tidsfrist
- Previous meeting follow-up (if applicable)
- Comments since last meeting («Historikk siden forrige møte»)
  - Includes case-level events in categories `general`, `avvik`, `tiltak`, and legacy `comment`.
    `meeting` events are excluded (they are the agenda-item anchors themselves). `whatsapp`
    events are excluded for now.
  - Window: events created after the most recent meeting at which **that case** appeared on the
    agenda, up to the start of the current meeting. This is per-case, not "since the previous
    meeting" globally. A case never previously on an agenda includes its full history.
  - The window ends at the meeting's `MeetingDate` + `MeetingTime`. When no time is recorded the
    window ends at the end of that day, so a missing time never silently drops an event.
  - `MeetingTime` is wall-clock local time, entered and displayed as such. It is converted to an
    absolute instant using the `App:TimeZone` setting (default `Europe/Oslo`) before comparison
    against `CaseEvent.CreatedAt`, which is UTC. If the configured zone cannot be resolved the app
    falls back to UTC and logs a warning rather than failing to start.
  - The category set must match the case timeline (`ICaseQueryService`) — the agenda PDF must
    never filter on a narrower set.
  - Events in categories `avvik` and `tiltak` are preceded by a coloured badge naming the
    category, using the same palette as the web UI: Avvik `#DC3545`, Tiltak `#FFC107`.
    `general` and legacy `comment` events get **no** badge — they are the ordinary case, and
    badging them would defeat the point of making deviations and measures stand out.
- Attachment references

**Minutes PDF**
- Meeting header (date, location)
- Attendance
- Approval of previous minutes
- For each agenda item: Title, CaseNumber, Decision, Follow-up, Attachments
- Eventuelt section
- Next meeting date

### User Management

**Roles**
- Two roles: **Admin** and **Regular user**
- The first user to register is automatically an admin and auto-approved
- All subsequent registrations start as unapproved regular users
- An unapproved user who logs in sees a "pending approval" page and cannot access the app
- Only admins can approve/unapprove users and toggle admin status
- An admin cannot remove their own admin status

**List Users (Admin only)**
- View all users with full name, email, approval status, admin status
- Approve or unapprove pending users
- Toggle admin status for other users
- Edit user (full name, email)

**Registration flow**
- New user registers with email + password (standard ASP.NET Identity)
- Account is created with `IsApproved = false`
- User sees "Din konto venter på godkjenning" on login until approved
- Any admin can approve the user from the user list

### Google Drive Backup

**Overview**
- A single admin links one Google Drive account; the app uploads compressed SQLite backups there
- Offsite copies are what allow local retention to stay short
- Restore is a documented manual procedure, not a UI feature

**Drive linking**
- Settings page (`/settings`): "Koble til Google Drive" starts an OAuth 2.0 flow (scope `drive.file`)
- Admin-only. Access and refresh tokens stored encrypted via ASP.NET Data Protection
  (`IDataProtector`, purpose `"DriveTokens"`)
- Shows link status, last upload result, and a "Koble fra" button that deletes the tokens

**Upload schedule**
- Background service checks every `GoogleDrive:BackupIntervalDays` (default 1) whether an upload is due
- Uploads the newest existing local backup — it does not create a separate snapshot
- Uploaded as `saksapp-backup-YYYY-MM-DD.db.gz`
- Each attempt recorded in `DriveBackupLog` (`AttemptedAt`, `BackupDate`, `Success`, `ErrorMessage`)
- No-op when no Drive is linked

**Drive-side retention**
- Keeps the newest `GoogleDrive:KeepCount` uploads (default 30), deleting older ones
- The `drive.file` scope only grants access to files this app created, so deletion cannot touch
  the user's other Drive content

**Restore (manual)**
- Download the chosen `saksapp-backup-*.db.gz` from Drive, gunzip, stop the container, replace
  `db/app.db`, start the container. Migrations apply on startup as usual.
- No restore UI, no staging file, no startup swap flag, no session invalidation logic

**Security**
- Tokens encrypted at rest; linking and unlinking are admin-only and written to the audit log

### Audit Log

**View Audit Log**
- Track all changes to: Cases, Meetings, Agenda Items
- Show: Timestamp, User, Action, Entity, Before/After values

### Case Import

**Import from HTML**
- Import cases from HTML export
- Map HTML fields to case fields
- Option to create new cases or update existing (by case number)

## Data Model

### Unified Event System

The unified event model replaces the previous separate entities (CaseComment, MeetingMinutesCaseEntry, BoardEvent, BoardEventCase).

### Entities
- **ApplicationUser** - Extended identity user
  - `IsApproved` - bool, default false; first user auto-true
  - `IsAdmin` - bool, default false; first user auto-true
- **DriveToken** - The single admin Google Drive link
  - `UserId`, `AccessToken` (encrypted), `RefreshToken` (encrypted), `TokenExpiry`, `LinkedAt`
- **DriveBackupLog** - Record of each backup upload attempt
  - `AttemptedAt`, `BackupDate`, `Success`, `ErrorMessage`
- **BoardCase** - Case information
- **CaseEvent** - Unified event entry (replaces CaseComment and BoardEvent)
  - Linked to Case via CaseEventCase
  - Optional MeetingEventLink for meeting context
- **CaseEventCase** - Many-to-many link between CaseEvent and BoardCase
- **MeetingEventLink** - Links CaseEvent to Meeting with meeting-specific metadata (replaces MeetingCase and MeetingMinutesCaseEntry)
  - Includes AgendaOrder, OfficialNotes, DecisionText, FollowUpText
- **Attachment** - File attachments (linked to CaseEvent or standalone)
- **Meeting** - Meeting metadata
- **MeetingMinutes** - Minutes header info (approval status, etc.)
- **PdfGeneration** - Log of generated PDFs

### Soft Deletes
All major entities support soft delete (IsDeleted, DeletedAt, DeletedByUserId).

## Technical Notes

### Database
- SQLite database
- Entity Framework Core for data access
- Auto-applied migrations on startup

### Email
- SMTP configuration for sending emails
- Used for password reset functionality

### Deployment hygiene

- `deployment/deploy-upcloud.sh` removes the transferred image tarball after `docker load` and
  prunes dangling images. Without this each deploy left ~1 GB of untagged image plus a 121 MB
  tarball behind; that accumulation, not the backups, was the largest consumer when the disk
  filled on 2026-09-08.
- Disk headroom is a standing operational concern: SQLite reports a full disk as
  `SQLITE_READONLY` ("attempt to write a readonly database"), which reads like a permissions
  fault and sends diagnosis in the wrong direction.
- **The deploy script always builds first.** It used to `docker save` whatever `saksappweb:latest`
  existed locally, so a stale image was shipped and the backup retention fixes were never live: the
  VM filled up with ~4 GB of hourly snapshots in spite of `Backup__MaxFiles`/`MaxTotalBytes`.
  `deploy-upcloud.sh` now runs `docker compose build saksappweb` and refuses to continue if the
  build fails.
- The image is streamed (`docker save | gzip | ssh … docker load`) rather than copied as a tarball,
  and the script checks free disk on the VM before loading. A deploy must never be the thing that
  fills the volume.

### Resource budget (production VM: ~850 MB RAM, 9.8 GB disk, shared with another app)
- `saksappweb`: `mem_limit` 448 MB (observed steady state ~120 MB; PDF export keeps every attachment's
  bytes, the merged document and decoded images in memory at once, so a tight cap would fail the
  core feature), `restart: unless-stopped`
  (also closes the "no restart after crash" gap), non-concurrent GC (`DOTNET_gcConcurrent=0`) to drop
  the background GC thread and its extra heap.
- Container logs use the `json-file` driver with `max-size`/`max-file` caps on every service, so
  logs cannot grow without bound.
- Backups: a snapshot is skipped when neither the database file nor its WAL has been modified
  since the newest existing snapshot (hourly snapshots of an idle database were ~1.5 GB/day of
  identical writes). Compression uses `CompressionLevel.Fastest`: the database is mostly PDFs and
  images, which are already compressed, so `SmallestSize` saved ~6 % for a lot of CPU.
- VM housekeeping lives in `deployment/vm-housekeeping.sh` (idempotent): disables services a headless
  container host does not need (ModemManager, udisks2, fwupd, upower, multipathd, acpid), caps the
  journal and rotates syslog by size, and cleans the apt cache and unused images. Failure mode
  recorded: with the disk full, `rsyslogd` loops on write errors and burns CPU and memory.

### Transport security

- The application is served over **HTTPS only**, in front of a **Caddy** reverse proxy that obtains
  and renews Let's Encrypt certificates automatically.
- The hostname comes from `SAKSAPP_DOMAIN` (set in `secret.env`, outside the repo); an A record for it must
  point at the VM. A bare IP address cannot be used: Let's Encrypt will not certify one and Google
  rejects it as an OAuth redirect host.
- Caddy publishes ports 80 and 443. Port 80 exists only to satisfy the ACME HTTP challenge and to
  redirect to HTTPS; Caddy does both by default.
- The application container does **not** publish a public port. It binds `127.0.0.1:8080` on the
  host for local debugging only, so the only public path in is through the proxy.
- The app trusts `X-Forwarded-For` and `X-Forwarded-Proto` via `UseForwardedHeaders`. Trusting
  them unconditionally is safe *because* the app port is not publicly reachable — if that ever
  changes, the proxy must be pinned with `KnownProxies` instead.
- Authentication cookies are marked `Secure` outside Development, and HSTS is enabled. HSTS was
  previously a no-op: browsers ignore the header when it arrives over plain HTTP.

### Data Protection
- ASP.NET Data Protection for antiforgery tokens
- Keys persisted to filesystem

### Working data outside the workspace
- The checkout holds code only. The live database, backups, Data Protection keys, credentials
  (`secret.env`, `caddy.env`), TLS state (Caddy data and config) and image exports live **outside**
  the repository, so a mistaken `git add`, a stale `.gitignore` or a copied worktree cannot leak them.
- **Local and production are separate, with no shared directory.** They were once the same folder, so
  a local refresh and a production deploy read and wrote the same credentials:
  - `~/.config/saksapp/local/` — placeholder credentials for the local compose stack (`secret.env`,
    `caddy.env`). Selected by `SAKSAPP_AUTH_DIR` in the untracked `.env`. Never deployed.
  - `~/.config/saksapp/prod/` — credentials for the server (`secret.env` incl. `UPCLOUD__HOST`, `caddy.env`).
    Selected by `SAKSAPP_PROD_AUTH_DIR`, read only by `deployment/*.sh`. The deploy scripts deliberately
    do not use `SAKSAPP_AUTH_DIR`, so a variable set for compose can never redirect a deploy.
  - `~/saksapp-data/{db,dp_keys,caddy_data,caddy_config}` — local working data.
- The deploy does **not** sync credentials by default: the server keeps its own copy, and pushing a
  local directory over it can silently replace working secrets with a stub. `SYNC_AUTH=1` opts in, and
  the script refuses unless both `secret.env` and `caddy.env` are present in the prod directory.
- `.env` is per checkout, not per user: two WSL users share this checkout, so paths are written
  `${HOME}/…` rather than `/home/<name>/…`. `.env.example` documents it.
- Local run: `docker-compose.override.yml` publishes the app on `127.0.0.1:${SAKSAPP_HTTP_PORT:-8080}`
  and runs it with `ASPNETCORE_ENVIRONMENT=Development`, so login works over plain HTTP (production
  cookies are `Secure`). The TLS proxy (`saksapp.test`, to exercise HSTS and secure cookies) is the
  opt-in compose profile `tls`, because it needs ports 80/443 that other local tools often hold.
  The deploy script sends only `docker-compose.yml` and `Caddyfile`, so none of this reaches production.
- **Debug user (local only)**: when the app runs with `ASPNETCORE_ENVIRONMENT=Development` **and**
  `DebugUser__Password` is set (in the local `secret.env`, never in the repository), startup ensures an
  approved, confirmed admin `debug@saksapp.test` with that password, so the local preview can be used
  without working e-mail confirmation. In any other environment, or without the variable, nothing is
  created. The password is generated per machine and is not written to code, tests, issues or commits.
  Automated tests do not use it: they create their own users with `CreateLoggedInClientAsync`, and the
  plan pages are rendered through the full pipeline as such a user.
- `deployment/*.sh` read `UPCLOUD__HOST` from the prod directory via `deployment/_env.sh`, and
  `deploy-upcloud.sh` builds its image stream without writing a tarball.

### Build context
- The Docker build context must exclude `auth/`, `db/`, `dp_keys/` and `*.tar`. These are already
  excluded from git; `.dockerignore` must mirror `.gitignore` so credentials, Data Protection keys
  and the live database never enter a build layer.
- Only the final multi-stage image is deployed, but intermediate layers are readable by anyone
  with access to the Docker daemon.

### Background Services
- Database backup service — periodic SQLite Online Backup API snapshots to `db/Backups/`
  - Interval: `Backup:IntervalMinutes` (default 60)
  - Each snapshot is gzip-compressed and named `app-<yyyyMMdd-HHmmss>.sqlite.gz`
  - Retention is bounded by BOTH limits, whichever binds first:
    - `Backup:MaxFiles` (default 48) — oldest deleted beyond this count
    - `Backup:MaxTotalBytes` (default 2 GB) — oldest deleted until the folder fits
  - The newest backup is never deleted, even if it alone exceeds `MaxTotalBytes`
  - A snapshot is compressed to a temporary name and moved into place atomically, so an
    interrupted run can never leave a truncated file that looks like a valid backup
  - Retention runs both before and after taking a snapshot: pruning first is what lets the service
    reclaim space on a full disk, which is precisely when the snapshot write would otherwise fail
  - Retention considers `.sqlite`, `.sqlite.gz` and `.sqlite.bz2` so historical formats are swept
    rather than orphaned
  - Ordering for deletion is by the timestamp in the filename, not filesystem timestamps
  - **Free-space floor**: if writing a snapshot would leave less than `Backup:MinFreeBytes`
    (default 1 GB) available on the backup volume, the backup is skipped and a warning logged.
    The backup system must never be the thing that fills the disk it is protecting.
  - Sizing note: the budget is a share of a small volume. The production VM has a 9.8 GB disk and
    the database grows roughly 8 MB/week from attachments, so `MaxTotalBytes` must be set per
    deployment rather than relying on the default
  - `deployment/download-backups.sh` mirrors these rules for the downloaded archive: it
    deduplicates and gzips new snapshots and prunes by the same two limits
- WhatsApp ingest buffer flush service - background timer that flushes pending message groups when the grouping window expires

### SQLite write-failure diagnostics
- When a command fails with SQLite error 8 (`SQLITE_READONLY`, "attempt to write a readonly
  database"), the app logs one diagnostic snapshot at Error level and changes no behaviour: the
  exception still propagates exactly as before. The same symptom has had different causes
  (full disk, stale handle), and a restart destroys the evidence, so the state is captured at the
  moment of failure.
- The snapshot contains: primary and extended SQLite error code; process uptime and user;
  free and total space on the database volume; existence, size, mtime and unix mode of `app.db`,
  `-wal`, `-shm` and `-journal`; the result of a non-modifying read-write open probe of `app.db`;
  this process's open file descriptors on the database files with their access mode
  (read-only/read-write) and whether the target is `(deleted)`; the database mount's options
  (`rw`/`ro`); and the file count and total size of `Backups/`.
- It never contains SQL parameters or any case content.
- Throttled to one snapshot per minute; suppressed occurrences are counted in the next one.
- **Backup source connection** (#26): the snapshot reads the database through its own connection with
  `Mode=ReadOnly`, `Cache=Private` and `Pooling=false`, never inheriting `Cache=Shared` or pooling from
  the app's connection string. With the inherited settings the read-only handle could be shared with
  the app's writers, which then failed with "attempt to write a readonly database". Regression test:
  `DatabaseBackupSharedCacheTests`, which runs in a serial collection because the SQLite pool is
  process-wide.
- Capturing must never throw or slow the failing request noticeably; every section is guarded.

### Testing

**Coverage Target**
- Minimum 75% code coverage for business logic
- Focus on services, controllers, and data transformation logic

### Passordrotasjon (drift)

`deployment/rotate_passwords.py` genererer nye tilfeldige passord for alle (eller utvalgte) brukere
direkte i SQLite-databasen, med appen stoppet. Passordene lagres som ASP.NET Identity v3-hash
(PBKDF2-HMAC-SHA512, 100000 iterasjoner) og `SecurityStamp` fornyes slik at eksisterende
innlogginger ugyldiggjøres. Klartekstpassord skrives kun til en 0600-fil utenfor repoet, aldri til
stdout. Databasen sikkerhetskopieres først, og alle brukere roteres i én transaksjon.

## Testability Architecture

To achieve the 75% coverage target, the codebase follows these architectural patterns:

### Service Layer Abstraction
All business logic is accessed through interfaces, enabling mocking in tests:

```csharp
// Query Services - Extract complex queries from controllers
public interface ICaseQueryService
{
    Task<IReadOnlyList<BoardCase>> GetFilteredCasesAsync(CaseStatus? status, string? assigneeUserId, bool showClosed, CancellationToken ct);
    Task<CaseDetailsVm> GetCaseDetailsAsync(int id, CancellationToken ct);
}

public interface IMeetingQueryService
{
    Task<IReadOnlyList<Meeting>> GetAllMeetingsAsync(CancellationToken ct);
    Task<Meeting?> GetMeetingWithAgendaAsync(int id, CancellationToken ct);
    Task<MeetingMinutesVm?> GetMeetingWithMinutesAsync(int id, CancellationToken ct);
}

public interface IUserDisplayService
{
    Task<Dictionary<string, string>> GetDisplayNamesAsync(IEnumerable<string> userIds, CancellationToken ct);
}

// Generator Services - Abstract external dependencies
public interface IPdfGenerator
{
    Task<byte[]> GenerateAgendaPdfAsync(int meetingId, CancellationToken ct);
    Task<byte[]> GenerateMinutesPdfAsync(int meetingId, CancellationToken ct);
}

public interface IHtmlCaseParser
{
    ParsedCaseData[] Parse(string html);
}

public interface IBackupService
{
    Task CreateBackupAsync(CancellationToken ct);
}
```

### Dependency Injection
All services are registered in Program.cs and injected via constructor:
- Scoped: ICaseQueryService, IMeetingQueryService, IUserDisplayService
- Singleton: IPdfGenerator, IBackupService

### Mocking Strategy
- **Database**: Use SQLite in-memory provider for integration tests
- **Email**: Mock IEmailSender interface
- **PDF**: Mock IPdfGenerator or use test implementation
- **User Manager**: Use TestUserManager implementation
- **Configuration**: Inject test values via IConfiguration

### Test Organization
- Unit tests for isolated logic (services, parsers)
- Integration tests for database operations
- Controller tests for HTTP request/response handling

---

## Implementation Phases

### Phase 0: Test Infrastructure (COMPLETE)
- Test project with xUnit, Moq, EF Core SQLite
- Initial tests for controllers and services
- Current coverage: ~9% (target: 75%)

### Phase 0.1: Testability Refactoring (NEXT)
Extract query logic and abstract external dependencies to enable effective mocking.

See TODO_ARCHIVE.md (completed) and GitHub issues (open work).

---

## Pentest Design: Phase 6A (User Roles and Approval)

This section documents the penetration test plan for the Phase 6A authentication and authorization feature. Each test case includes: the attack vector, how to test it, and the expected (correct) outcome.

### Attack Surface

| Component | Entry points |
|-----------|-------------|
| `RequireApprovedUserMiddleware` | All authenticated routes except `/PendingApproval/*`, `/Account/*`, `/Identity/*`, static assets |
| `AdminOnlyFilter` | `UsersController` (all actions) |
| `AppUserManager.CreateAsync` | Registration form (`/Identity/Account/Register`) |
| `UsersController` (Approve/Unapprove/ToggleAdmin) | POST forms in `/Users/Index` |
| `PendingApprovalController` | `/PendingApproval/Index` |

### Test Cases

#### T6A-01 — Approval bypass via direct URL
**Threat**: Unapproved authenticated user navigates directly to a protected page.  
**How to test**: Register a new account (do not have it approved), log in, then GET `/Cases/Index` directly.  
**Expected**: 302 redirect to `/PendingApproval/Index`. No case data returned.  
**Failure indicator**: Any 200 response with app content.

#### T6A-02 — Approval bypass via middleware-exempt paths
**Threat**: Unapproved user crafts a URL that looks like an exempt path but accesses app functionality.  
**How to test**: As unapproved user, try GETs to `/Account/foo/../../Cases`, `/css/../Cases/Index`, `/Identity/../Cases`.  
**Expected**: These paths should not resolve to protected actions (ASP.NET routing + Kestrel normalise paths before routing). Verify each returns 302 to pending-approval or 404, never app content.  
**Failure indicator**: App content served to unapproved user through a path-traversal-style URL.

#### T6A-03 — Admin action without admin status
**Threat**: Regular (approved but non-admin) user calls `POST /Users/Approve` or `POST /Users/ToggleAdmin`.  
**How to test**: Log in as a non-admin approved user; POST to `/Users/Approve?id=<some-user-id>` with a valid CSRF token.  
**Expected**: 403 Forbidden from `AdminOnlyFilter`.  
**Failure indicator**: 200 or 302 indicating the action executed.

#### T6A-04 — Admin action as unapproved user
**Threat**: Unapproved user calls admin endpoints directly, bypassing the approval middleware through middleware ordering.  
**How to test**: As unapproved authenticated user, POST to `/Users/Approve?id=<some-user-id>`.  
**Expected**: 302 to `/PendingApproval/Index` (middleware fires before `AdminOnlyFilter`).  
**Failure indicator**: 403 would be acceptable too; 200/redirect to Index would indicate bypass.

#### T6A-05 — Self-approval via mass assignment
**Threat**: A user sets `IsApproved=true` or `IsAdmin=true` by injecting form fields into a POST request.  
**How to test**: POST to `/Users/Edit?id=<own-id>` with extra fields `IsApproved=true&IsAdmin=true`.  
**Expected**: `Edit` POST only processes `fullName`; `IsApproved`/`IsAdmin` are not model-bound there (they are set only via explicit `Approve`/`ToggleAdmin` actions). Verify the DB values are unchanged.  
**Failure indicator**: User's `IsApproved` or `IsAdmin` flips to true after the request.

#### T6A-06 — CSRF on admin actions
**Threat**: Forged cross-site requests that trigger Approve/Unapprove/ToggleAdmin without the user's knowledge.  
**How to test**: Craft a form on an external page that POSTs to `/Users/Approve?id=<victim-id>` and load it while logged in as admin. The form lacks the `__RequestVerificationToken` field.  
**Expected**: 400 Bad Request (`ValidateAntiForgeryToken` rejects the request).  
**Failure indicator**: 302 redirect to Index (action executed).

#### T6A-07 — IDOR on Approve/Unapprove/ToggleAdmin
**Threat**: Admin sets another admin's `IsAdmin=false` or unapproves a co-admin.  
**How to test**: Log in as Admin A; POST `ToggleAdmin` with `id=<Admin-B's-ID>`. Also POST `Unapprove` with `id=<Admin-B's-ID>`.  
**Expected**: ToggleAdmin succeeds (spec only prevents self-demotion, not cross-admin toggling — this is by design). Unapprove also succeeds. Document this is accepted behaviour: admins can manage each other.  
**Note**: If the deployment has exactly one admin, the admin can lock everyone out by unapproving all users. Accept as a known risk; the first-user remains the recovery path (factory reset via DB).

#### T6A-08 — Admin self-demotion via direct POST
**Threat**: Admin bypasses the UI check and POSTs `ToggleAdmin` with their own ID directly (e.g. via curl).  
**How to test**: Log in as admin; POST `/Users/ToggleAdmin` with `id=<own-ID>` and a valid CSRF token.  
**Expected**: Controller returns redirect to Index without changing the flag (the server-side check in `ToggleAdmin` compares `currentUser.Id == id` and skips the toggle).  
**Failure indicator**: `IsAdmin` becomes false for the current user after the POST.

#### T6A-09 — First-user race condition (concurrent registration)
**Threat**: Two users register simultaneously; both see `Users.Count() == 1` after their own CreateAsync and both get auto-admin.  
**How to test**: Use two browser sessions (or a tool) to submit the registration form at the same time to a fresh database.  
**Expected**: In practice SQLite serialises writes, so only one of the two will see Count==1. The second sees Count==2. Manual test; document the result.  
**Note**: This is an inherent limitation of the optimistic count check. On a fresh install only one administrator should exist, so the risk is low (SQLite single-writer model mitigates this). If PostgreSQL is adopted later, this should be revisited with a DB-level constraint.

#### T6A-10 — Pending approval page accessible without login
**Threat**: Anonymous user navigates to `/PendingApproval/Index` to scrape the page or bypass something.  
**How to test**: Log out, then GET `/PendingApproval/Index`.  
**Expected**: 302 redirect to the login page (`[Authorize]` on `PendingApprovalController` triggers the Identity redirect).  
**Failure indicator**: 200 response with the pending approval message (information disclosure, minor).

### Tools

- Browser DevTools / curl / Burp Suite Community for manual request crafting
- The existing `docker compose up` stack for a local test environment

### Pass Criteria

All T6A-01 through T6A-10 behave as documented in "Expected" above.  
Any "Failure indicator" outcome constitutes a finding that must be fixed before Phase 6A is considered production-ready.

---

## Valgfrie fremtidige planer

Features that have been considered but deprioritised or deferred indefinitely.

### Per-sak kommunikasjonskanal

Each case could get its own real-time channel (e.g. a dedicated WhatsApp group or in-app thread) where board members can discuss the case asynchronously. Open question: a board member may be involved in many cases simultaneously, which would create many channels. Deferred; revisit if users express this need explicitly.

### Arkivering av lukkede saker

Closed cases and their events could be moved into separate archive storage, keeping the live
database small. Attachments are stored as BLOBs in the database by design — they are an integral
part of the case documentation and are not moving to the filesystem — so archiving closed cases is
the durable answer to database growth, and therefore to backup size. Deferred for future
consideration; not designed or scheduled.

### Jotta-backup (alternativ til Google Drive)

Jotta is a Norwegian cloud storage service that supports WebDAV. As an alternative to the Google Drive OAuth integration in Phase 6B, backups could be pushed to Jotta via WebDAV — simpler to implement (no OAuth app registration, credential-based auth) but less universal. Deferred in favour of Google Drive; revisit if users prefer Jotta.