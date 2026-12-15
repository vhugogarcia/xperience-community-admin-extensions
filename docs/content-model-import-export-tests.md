# Content model Export / Import: test plan and results

This document covers the tests of the **Export** and **Import** pages of the Content types application:

1. **Unit tests** (MSTest). They run without Kentico or a database and cover the package format, the parser, the preview (diff) and the `repository.config` builder.
2. **End-to-end tests** in the browser against two real databases. They cover the whole flow: export from one instance, import into another, and check that the GUIDs of every content type, field and schema are the same on both, so Content Sync keeps working between them.

## 1. Unit tests

```bash
dotnet test tests/XperienceCommunity.AdminExtensions.Tests
```

The project is `tests/XperienceCommunity.AdminExtensions.Tests` (MSTest 4, .NET 10). The internal classes are visible to it through `InternalsVisibleTo`. Fixtures are Continuous Deployment repository folders written to a temporary folder by `RepositoryBuilder`, in the same layout and XML shape Kentico produces.

| Class | Tests | What it covers |
|---|---|---|
| `RepositoryConfigBuilderTests` | 21 | `Version="2"` (capital V) and `CreateUpdate`; never `IncludedContentItemsOfType`; code name filters; schemas only (no content types); schemas off; invalid code names (`%`, `;`, spaces, empty) rejected; duplicates removed; excluded object types written; binding types allowed only when their option is on. |
| `ContentModelRepositoryTests` | 12 | Parsing content types (fields, system fields, schema references, properties), the schemas class, channel and allowed-child bindings; `repository.config` and `.lock` ignored; files outside the content model reported; canonical XML ignores attribute order and whitespace; `ReadSchemaNames`. |
| `ContentModelPackageArchiveTests` | 24 | Create/extract round trip (no `.lock`); camelCase manifest; rejected: not a zip, content items, pages, users, other extensions, nested folders, zip slip (`../`), absolute paths, backslashes, extra root files, missing or invalid manifest, too large once uncompressed, more than 5000 files; the four allowed object type folders accepted. |
| `ContentModelDifferTests` | 39 | New content types (with and without schemas, schema present only on the target, schema missing); unchanged types and schemas are skipped (also when only the schemas class GUID differs); added fields; data loss for removed fields, renamed columns, data type changes, smaller sizes and removed schema usage; no data loss for removed system fields, larger sizes and caption changes; property changes; GUID conflicts (same name with a different GUID, same GUID with a different name, same column with a different field GUID, same schema name with a different GUID); schemas-only packages; schema fields added and schemas removed; channel and allowed-child bindings (missing channel, missing child, identical binding skipped, option off); reference warnings (unknown content type, taxonomy); totals. |

| `ColumnTypeChangeTests` | 37 | Data type and size changes classified as **safe** (values kept), **may fail** (values kept, but a value that doesn't fit makes the import of that content type fail and nothing changes) or **data loss** (the import succeeds and values change). The rows verified against SQL Server are marked in the code. |
| `RestoreErrorFormatterTests` | 4 | A restore error (nested exceptions with stack traces) becomes one line with the object and the root cause. |
| `ImportOutcomeTests` | 4 | The Results step: an object is **Created** or **Updated** when it matches the package after the import, **Failed** when it still differs (the others are still reported as imported), **Skipped** when it was unchanged, and **Not verified** when the second comparison couldn't run. |

**Result (2026-12-08):** 141 passed, 0 failed.

## 2. End-to-end tests

### Setup

- One web app (a site running Xperience by Kentico 31.11.0) with two local databases:
  - **DB-L**: the "local" instance, the source of the content model.
  - **DB-S**: a clone of stage, the target.
  - Only one is active at a time: the other connection string is commented out in `appsettings.Development.json`. To switch, swap the comment and restart the site.
- Before the tests, both databases had the same content model: all 318 GUID keys of the site's own content types matched.
- An administrator account that exists only in the local databases.
- The pages were driven with Playwright (Chrome, headless) through the real admin UI: content types, fields and schemas were created in the Kentico editors, packages were downloaded from the Export page and uploaded on the Import page.
- GUIDs were compared with a small read-only SQL query against both databases. It reads `CMS_Class` (`ClassName`, `ClassGUID`, the `guid` of every `field` and `schema` in `ClassFormDefinition`), `CMS_ContentTypeChannel` and `CMS_AllowedChildContentType`, then lists every key as MATCH, MISMATCH, or ONLY-IN-L / ONLY-IN-S.

All test objects use the `QA` prefix and were deleted from both databases afterwards (section 2.4).

### 2.1 Objects created on DB-L

| Object | Kind | Details |
|---|---|---|
| `QA.Plain` | Reusable content type, no schemas | `QAPlainTitle` (text 200), `QAPlainBody` (long text) |
| `QAMeta` | Reusable field schema | `QAMetaKeywords` (text 100) |
| `QA.WithSchema` | Reusable content type | `QAWithSchemaTitle`, uses `QAMeta` |
| `QA.Page` | Page content type | `QAPageHeading`, uses `QAMeta`, allowed in channel `A`, allows `QA.Page` as child |
| `QA.Conflict` | Reusable content type | `QAConflictName`. Also created separately on DB-S, to get a conflict. |

### 2.2 Packages

| Package | Exported from DB-L | Export button label |
|---|---|---|
| P1 | `QA.Plain`, schemas off | Export 1 content type |
| P2 | `QA.WithSchema` + schemas | Export 1 content type + schemas |
| P3 | No content types, schemas on | Export reusable field schemas only |
| P4 | `QA.Page` + schemas + bindings | Export 1 content type + schemas |
| P5 | The 9 page types of the site + schemas | Export 9 content types + schemas |
| P6 | `QA.Plain` + `QA.WithSchema` + schemas | Export 2 content types + schemas |
| P7 | `QA.Conflict` | Export 1 content type |
| P8 | `QA.Plain` + schemas, after adding `QAPlainSubtitle` to the type and `QAMetaAuthor` to the schema | Export 1 content type + schemas |
| P9 | `QA.Plain`, after deleting `QAPlainBody` and reducing `QAPlainTitle` from 200 to 50 | Export 1 content type |
| N1 | P1 with `xperienceVersion` changed to 31.10.0 | (tampered) |
| N2 | P1 plus `repository/@global/cms.contentitem/qa.item.xml` | (tampered) |
| N3 | P1 plus `repository/@global/cms.contenttype/../../../evil.xml` | (tampered) |
| N4 | P1 without `manifest.json` | (tampered) |
| N5 | A text file renamed to `.zip` | (tampered) |

Every package contained only `manifest.json`, `repository/repository.config` and files under `cms.contenttype`, `cms.class`, `cms.contenttypechannel` and `cms.allowedchildcontenttype`. The generated `repository.config` excluded `cms.alternativeform`, `cms.contentworkflowcontenttype`, `cms.query`, `cms.webpagescopecontenttype`, `emaillibrary.emailtemplatecontenttype` and `kenticotagmanager.channelcodesnippetitemcontenttype`.

### 2.3 Test cases and results (2026-12-07, Xperience 31.11.0)

| ID | Scenario | Steps | Expected | Result |
|---|---|---|---|---|
| E-00 | Pages are in the menu | Open Content types | **Export** and **Import** items in the left menu, each with its own page | Pass |
| E-01 | New content type without schemas | Import P1 into DB-S | Preview: `QA.Plain` **New** with 2 added fields; import succeeds and is verified | Pass |
| E-02 | New content type that uses a schema | Import P2 into DB-S (after E-04) | `QA.WithSchema` **New** with "+ Schema usage QAMeta"; schemas **Unchanged**, so the log shows that only the content type was written | Pass |
| E-03 | Reimport after adding fields | Add `QAPlainSubtitle` to `QA.Plain` and `QAMetaAuthor` to `QAMeta` on DB-L, export P8, import into DB-S | `QA.Plain` and the schemas **Changed** with "+ Field" lines and no data loss; the existing content item keeps its values | Pass |
| E-04 | Schemas only | Export with no content type selected (P3), import into DB-S | The button reads "Export reusable field schemas only"; the file is named `content-model-<date>-schemas.zip`; preview shows "+ Schema QAMeta" and its field; import is verified | Pass |
| E-05 | Reusable content types | Preview P6 on DB-S after E-01 and E-02 | All 3 items **Unchanged**, "Nothing to import", no Import button | Pass |
| E-06 | Page type with bindings | Import P4 into DB-S | `QA.Page` **New** with "+ Schema usage QAMeta", "+ Channel A", "+ Allowed child type QA.Page"; the log shows the content type, the channel binding and the child binding written | Pass |
| E-07 | The site's real page types | Preview P5 (9 page types) on DB-S, without importing | All 9 page types **Unchanged**; only the schemas **Changed**, because `QAMeta` existed only on DB-L | Pass |
| E-08 | Data loss with existing content | Create and save a `QA.Plain` item on DB-S. On DB-L delete `QAPlainBody` and reduce `QAPlainTitle` to 50, export P9, preview and import into DB-S | Red box lists both changes (since E-25 the size reduction is a "may fail" warning instead, and only the removal needs confirming); the Import button is disabled until "I understand that this data will be lost" is checked; after import, the item still exists, its title is kept, and the `QAPlainBody` column is gone | Pass |
| E-09 | Reimport of the same package | Import P1 and P9 again | **Unchanged**, "Nothing to import", no Import button | Pass |
| E-10 | Same code name, different GUID | Create `QA.Conflict` separately on DB-S, preview P7 | **Conflict** with an error that explains the GUIDs differ; no Import button | Pass |
| E-11 | Older package after a newer one | Preview P8 on DB-S after E-08 | Shows the reverse changes ("+ Field QAPlainBody", size 50 → 200), so importing an old package would roll the model back. Not imported. | Pass (expected behaviour, see findings) |
| E-12 | Different Xperience version | Upload N1 | Error: the package was exported from 31.10.0 but this instance runs 31.11.0; no Import button | Pass |
| E-13 | Package with a content item | Upload N2 | Rejected: "contains files that aren't part of a content model" | Pass |
| E-14 | Zip slip | Upload N3 | Rejected, nothing extracted | Pass |
| E-15 | Missing manifest | Upload N4 | Rejected: "The package has no manifest.json" | Pass |
| E-16 | Not a zip | Upload N5 | Rejected: "The file isn't a valid .zip package" | Pass |
| E-20 | Compatible type changes | On DB-S, `QA.Types` with an item (integer 42, text "abc", decimal 4.75). Import a package with integer → long integer and text → long text | Values kept. Before the fix both were flagged as data loss; now they are shown as compatible ("Existing values are kept") | Pass (after fix) |
| E-21 | Type change a value can't survive | Import long text → integer while the value is "abc" | Shown as "may fail" (amber, no confirmation). The import fails with *'QA Types' couldn't be imported: Conversion failed when converting the nvarchar value 'abc' to data type int*; the definition and the data are unchanged | Pass (after fix: the error used to be a full stack trace) |
| E-22 | Type change that loses data | Import decimal → integer (value 4.75) | Shown as data loss ("4.75 becomes 4"), Import disabled until confirmed. Without the check, SQL Server stores 4 | Pass |
| E-23 | Number to text | Import long integer → text (200) | "42" kept | Pass |
| E-24 | Text shorter than an existing value | Import long text → text (2) with "abc" | Import fails ("String or binary data would be truncated"), nothing changed: values are never cut | Pass |
| E-25 | Text shorter, values fit | Import text (200) → text (2) with "42" | Import succeeds, value kept | Pass |
| E-17 | Audit trail | Read the Event log on DB-S | One `IMPORT` entry per import, with the user, the package source, date and SHA-256 hash | Pass |
| E-18 | GUIDs identical on both databases | Run the GUID comparison after E-08 | All 41 keys MATCH: 3 content types and their 13 fields, 5 schemas and their 16 fields (including `QAMetaKeywords` and `QAMetaAuthor`), 2 schema usages, 1 channel binding and 1 allowed-child binding. Only the 5 keys of the separately created `QA.Conflict` differ, which is what E-10 blocks. | Pass |
| E-19 | Existing model untouched | Run the GUID comparison for the site's content types | 321 keys, 0 differences (318 before, plus `QAMeta` and its 2 fields) | Pass |

### 2.3.1 Import wizard (2026-12-08, DB-S)

The Import page became a three-step wizard (Package → Review → Results). These cases ran in the browser on DB-S with packages from section 2.2 and the type-change packages of E-20 to E-25 (`QA.Types`, removed afterwards).

| # | Scenario | Steps | Expected | Result |
|---|---|---|---|---|
| W-01 | Not a zip | Choose N5 | Step 1: "Zip package with a manifest" fails, the following checks show "Not checked", "This package can't be imported", **Next** disabled | Pass |
| W-02 | Version mismatch | Choose N1 | The first three checks pass, "Same Xperience version" fails with the reason, **Next** disabled, package summary shown | Pass |
| W-03 | Valid package | Choose T0 | All seven checks pass, "The package is valid: …", package summary with the full SHA-256, **Next** enabled | Pass |
| W-04 | Review grid | **Next** | Stepper "✓ Package › 2. Review", cards (new, to change, no changes, conflicts), totals of added / modified / removed fields, the object row expanded to its field table | Pass |
| W-05 | All changes view | Click **All changes** | One row per change with its object; filter tabs with counts | Pass |
| W-06 | Back | **Back**, then **Next** | Step 1 keeps the file and its checks; the review is the same | Pass |
| W-07 | May fail | Review T0 against the converted `QA.Types` | Amber "may fail" rows and warnings for long integer → integer and long text → text (200); "Safe" for integer → decimal; Import enabled without confirmation | Pass |
| W-08 | Results | **Import** | Step 3: "Import completed", "Verified", cards (Created/Updated/Skipped/Failed), the Expected and imported table (Update → Updated), log with level filters | Pass |
| W-09 | Log filter and download | Click **Warnings**, then **Download log** | Only warnings listed; `content-model-import-log.txt` with the file, SHA-256, start time, duration, result, objects and every log line | Pass |
| W-10 | Data loss | Choose X3, **Next** | Red row and pill for decimal → integer, the confirmation box, Import disabled until "I understand that this data will be lost" is checked | Pass |
| W-11 | Data loss import | Confirm and import | Updated 1, verified; the log has a Warning line naming the confirmed data loss | Pass |
| W-12 | Start again | **Import another package** | Back to step 1 with no file | Pass |
| W-13 | Nothing to import | Choose X3 again, **Next** | No changes 1, the object marked "Identical, skipped", the warning "Nothing to import", Import disabled | Pass |

### 2.4 Cleanup

On both databases, through the admin UI:

1. The `QA.Plain` content item was moved to the recycle bin and deleted permanently (DB-S only).
2. `QA.Page`, `QA.WithSchema`, `QA.Plain` and `QA.Conflict` were deleted.
3. The `QAMeta` schema was deleted.

Afterwards, both databases had no `QA.*` classes, no `QA_*` tables, no `QAMeta*` columns in `CMS_ContentItemCommonData` and no `QA*` content items. The GUID comparison of the site's content types was back to 318 keys, 0 differences. The Event log entries of the run were kept.

### 2.5 Findings

| # | Finding | Status |
|---|---|---|
| 1 | Unstyled text on both pages (file name, item names, non-destructive change lines) was red: the admin shell sets `color: rgb(255, 0, 0)` on template content so unstyled text stands out. | Fixed: the pages set the admin's text colour (`#151515`); only data-loss lines are red now. |
| 2 | Two messages still referred to a single "Import / Export page". | Fixed. |
| 3 | Importing an older package rolls the model back (E-11). This is by design: the package is the source of truth, and the preview shows every change before anything is written. | Documented: commit each package with the code that needs it, and import packages in order. |
| 4 | "Allowed in scopes" (`cms.webpagescopecontenttype`) isn't part of a package, because scopes belong to a website channel's content tree. | By design: set scopes on each instance. |
| 5 | The first import creates `App_Data/CIRepository/repository.config` in the web app: Kentico writes its default Continuous Integration config the first time its CD engine runs in the process. The package's own work happens in temp folders, which were all deleted. | Expected Kentico behaviour: add `App_Data/CIRepository` to the site's `.gitignore`. |
| 6 | Every data type change was flagged as data loss, even compatible ones (E-20), and smaller text sizes were described as "truncated" although SQL Server refuses to cut values (E-24). | Fixed: changes are classified as safe, may fail or data loss (`ColumnTypeChange`), based on the SQL Server behaviour measured in E-20 to E-25. Only data loss needs confirming. |
| 7 | A failed import showed the whole restore exception with stack traces (E-21). | Fixed: one line with the object and the cause; the full text stays in the Event log. |
| 8 | The preview repeated the target's Xperience version next to the package's, although a different version is already an error. | Removed. |

### 2.6 Not covered in the browser

These cases are covered by unit tests or by code review, not in the browser run:

- A non-administrator user: no such account exists in the local databases. The page shows "Administrators only" and both commands return an error when the user isn't an administrator.
- `ContentModel.ExportEnabled` / `ImportEnabled` set to `false`.
- Headless and email content types: they use the same object types and code paths as reusable ones.
- Renamed columns and taxonomy references (unit tests). Data type changes were tested in E-20 to E-25 on DB-S only, by importing packages whose field types were edited.
- Packages over `MaxPackageSizeMB` (checked in the browser before upload, and on the server).

## 3. Running the end-to-end tests again

1. Make sure both databases have the same content model, and that the account you use is an administrator.
2. On the source instance, create the objects of section 2.1 and export the packages of section 2.2 from **Content types > Export**.
3. Switch to the target database, restart the site, and run E-01 to E-17 from **Content types > Import**, in the order of the table (E-04 before E-02).
4. Switch back to the source, make the changes of E-03 and E-08, export P8 and P9, switch to the target and import them.
5. Compare the GUIDs of both databases with a read-only query over `CMS_Class.ClassGUID` and the `guid` attributes of the `field` and `schema` elements of `ClassFormDefinition` (and of `CMS.ContentItemCommonData` for schemas).
6. Delete the `QA` objects from both databases (section 2.4).
