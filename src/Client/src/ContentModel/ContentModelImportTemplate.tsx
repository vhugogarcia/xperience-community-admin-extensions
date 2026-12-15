import React, { useRef, useState } from "react";
import { usePageCommand } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Checkbox,
  Headline,
  HeadlineSize,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import { colors, formatDate, formatSize, Manifest, MessageList, pageStyle, panelStyle } from "./shared";

// ---------- Server contracts (camelCase versions of the C# classes) ----------

interface ContentModelImportTemplateProps {
  isConfigured: boolean;
  importEnabled: boolean;
  isAdministrator: boolean;
  maxPackageSizeMB: number;
  xperienceVersion?: string | null;
}

interface Change {
  kind: string;
  target: string;
  name: string;
  detail?: string | null;
  dataLoss: boolean;
  mayFail: boolean;
  dataLossKey?: string | null;
  owner?: string | null;
}

interface PreviewItem {
  kind: string;
  name: string;
  displayName?: string | null;
  contentTypeType?: string | null;
  status: string;
  changes: Change[];
}

interface Check {
  name: string;
  status: "Passed" | "Warning" | "Failed" | "NotRun";
  detail?: string | null;
}

interface Preview {
  canApply: boolean;
  checks: Check[];
  manifest?: Manifest | null;
  targetXperienceVersion: string;
  packageHash?: string | null;
  errors: string[];
  warnings: string[];
  items: PreviewItem[];
  dataLoss: Change[];
  newCount: number;
  changedCount: number;
  unchangedCount: number;
}

interface ItemResult {
  kind: string;
  name: string;
  displayName?: string | null;
  contentTypeType?: string | null;
  planned: string;
  outcome: "Created" | "Updated" | "Skipped" | "Failed" | "NotVerified";
  changeCount: number;
}

interface LogEntry {
  level: "Info" | "Warning" | "Error";
  message: string;
}

interface ImportResult {
  success: boolean;
  preview?: Preview | null;
  verified: boolean;
  items: ItemResult[];
  startedUtc?: string | null;
  durationMs: number;
  log: LogEntry[];
  errors: string[];
  warnings: string[];
}

interface ImportArguments {
  fileName?: string | null;
  packageBase64: string;
  acknowledgedDataLoss: string[];
}

type Step = "package" | "review" | "results";

interface PackageFile {
  name: string;
  size: number;
  base64: string;
}

const EVENT_SOURCE = "ContentModelImportExport";

// ---------- Small helpers ----------

const statusColor = (status: string): string =>
  ({ New: colors.new, Changed: colors.changed, Conflict: colors.conflict, Created: colors.new, Updated: colors.changed, Failed: colors.error, NotVerified: colors.warning })[
    status
  ] ?? colors.unchanged;

const statusLabel = (status: string): string => (status === "NotVerified" ? "Not verified" : status);

const plannedLabel = (planned: string): string => ({ New: "Create", Changed: "Update", Unchanged: "Skip", Conflict: "Blocked" })[planned] ?? planned;

const typeLabel = (item: { kind: string; contentTypeType?: string | null }): string =>
  item.contentTypeType ? `${item.contentTypeType} content type` : item.kind;

const changeSymbol = (kind: string): string => ({ Added: "+", Removed: "−", Renamed: "→" })[kind] ?? "~";

const plural = (count: number, word: string): string => `${count} ${word}${count === 1 ? "" : "s"}`;

const readAsBase64 = (file: File): Promise<string> =>
  new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      const value = String(reader.result ?? "");
      resolve(value.substring(value.indexOf(",") + 1));
    };
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(file);
  });

const downloadText = (fileName: string, text: string) => {
  const url = URL.createObjectURL(new Blob([text], { type: "text/plain;charset=utf-8" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
};

// ---------- Look ----------

const tableStyle: React.CSSProperties = { width: "100%", borderCollapse: "collapse", fontSize: 14 };
const thStyle: React.CSSProperties = {
  textAlign: "left",
  fontWeight: 500,
  color: colors.muted,
  padding: "8px 10px",
  borderBottom: `1px solid ${colors.border}`,
  whiteSpace: "nowrap",
};
const tdStyle: React.CSSProperties = { padding: "8px 10px", borderTop: `1px solid ${colors.border}`, verticalAlign: "top" };
const numberStyle: React.CSSProperties = { ...tdStyle, textAlign: "right", fontVariantNumeric: "tabular-nums" };
const mutedStyle: React.CSSProperties = { color: colors.muted };

const Badge = ({ status, label }: { status: string; label?: string }) => (
  <span
    style={{
      display: "inline-block",
      minWidth: 76,
      textAlign: "center",
      padding: "1px 8px",
      borderRadius: 10,
      fontSize: 12,
      fontWeight: 600,
      color: "#fff",
      background: statusColor(status),
      whiteSpace: "nowrap",
    }}
  >
    {label ?? statusLabel(status)}
  </span>
);

const Pill = ({ text, color }: { text: string; color: string }) => (
  <span
    style={{
      display: "inline-block",
      padding: "0 8px",
      borderRadius: 10,
      fontSize: 12,
      fontWeight: 600,
      color,
      border: `1px solid ${color}`,
      whiteSpace: "nowrap",
    }}
  >
    {text}
  </span>
);

/** Data loss and may-fail changes are flagged; a modification that keeps every value is marked safe. */
const ImpactPill = ({ dataLoss, mayFail, safe }: { dataLoss: boolean; mayFail: boolean; safe?: boolean }) =>
  dataLoss ? (
    <Pill text="Data loss" color={colors.error} />
  ) : mayFail ? (
    <Pill text="May fail" color={colors.warning} />
  ) : safe ? (
    <Pill text="Safe" color={colors.success} />
  ) : null;

const SummaryCard = ({ label, value, note, color, testId }: { label: string; value: number; note: string; color: string; testId?: string }) => (
  <div
    data-testid={testId}
    style={{
      flex: "1 1 170px",
      background: "#fff",
      border: `1px solid ${colors.border}`,
      borderTop: `4px solid ${color}`,
      borderRadius: 8,
      padding: "12px 16px",
    }}
  >
    <div style={{ fontSize: 13, color: colors.muted }}>{label}</div>
    <div style={{ fontSize: 28, fontWeight: 700, color: value > 0 ? color : colors.text, lineHeight: 1.3 }}>{value}</div>
    <div style={{ fontSize: 12, color: colors.muted }}>{note}</div>
  </div>
);

const Cards = ({ children, testId }: { children: React.ReactNode; testId?: string }) => (
  <div data-testid={testId} style={{ display: "flex", gap: 12, flexWrap: "wrap" }}>
    {children}
  </div>
);

/** Tabs used to filter a grid: "Label (count)", the current one underlined. */
const FilterTabs = <T extends string>({
  options,
  value,
  onChange,
  testId,
}: {
  options: { value: T; label: string; count?: number }[];
  value: T;
  onChange: (value: T) => void;
  testId?: string;
}) => (
  <div data-testid={testId} style={{ display: "flex", gap: 4, flexWrap: "wrap", borderBottom: `1px solid ${colors.border}` }}>
    {options.map((o) => (
      <button
        key={o.value}
        type="button"
        onClick={() => onChange(o.value)}
        style={{
          background: "none",
          border: "none",
          borderBottom: `3px solid ${o.value === value ? colors.changed : "transparent"}`,
          padding: "6px 10px",
          cursor: "pointer",
          fontSize: 14,
          fontWeight: o.value === value ? 600 : 400,
          color: o.value === value ? colors.text : colors.muted,
        }}
      >
        {o.label}
        {o.count !== undefined ? ` (${o.count})` : ""}
      </button>
    ))}
  </div>
);

const STEPS: { id: Step; label: string }[] = [
  { id: "package", label: "Package" },
  { id: "review", label: "Review" },
  { id: "results", label: "Results" },
];

/** The wizard's progress: done steps with a check, the current one in bold, the next ones muted. */
const Stepper = ({ step }: { step: Step }) => {
  const current = STEPS.findIndex((s) => s.id === step);
  return (
    <nav data-testid="wizard-steps" aria-label="Import steps" style={{ display: "flex", gap: 10, alignItems: "center", flexWrap: "wrap", fontSize: 15 }}>
      {STEPS.map((s, i) => (
        <React.Fragment key={s.id}>
          {i > 0 && <span style={{ color: colors.muted }}>›</span>}
          <span
            data-testid={`step-${s.id}`}
            aria-current={i === current ? "step" : undefined}
            style={{ fontWeight: i === current ? 700 : 400, color: i < current ? colors.success : i === current ? colors.text : colors.muted }}
          >
            {i < current ? "✓ " : `${i + 1}. `}
            {s.label}
          </span>
        </React.Fragment>
      ))}
    </nav>
  );
};

// ---------- Step 1: package ----------

const checkIcon: Record<Check["status"], { symbol: string; color: string }> = {
  Passed: { symbol: "✓", color: colors.success },
  Warning: { symbol: "!", color: colors.warning },
  Failed: { symbol: "✕", color: colors.error },
  NotRun: { symbol: "○", color: colors.muted },
};

const ChecksList = ({ checks }: { checks: Check[] }) => (
  <div data-testid="checks" style={{ border: `1px solid ${colors.border}`, borderRadius: 8 }}>
    {checks.map((c, i) => (
      <div
        key={c.name}
        data-testid={`check-${c.status}`}
        style={{ display: "flex", gap: 12, padding: "8px 12px", borderTop: i === 0 ? "none" : `1px solid ${colors.border}`, alignItems: "baseline" }}
      >
        <span style={{ color: checkIcon[c.status].color, fontWeight: 700, width: 16, textAlign: "center" }}>{checkIcon[c.status].symbol}</span>
        <span style={{ fontWeight: 600, flex: "0 0 340px", color: c.status === "NotRun" ? colors.muted : colors.text }}>{c.name}</span>
        <span style={{ color: c.status === "Failed" ? colors.error : c.status === "Warning" ? colors.warning : colors.muted }}>
          {c.status === "NotRun" ? "Not checked" : c.detail}
        </span>
      </div>
    ))}
  </div>
);

const PackageSummary = ({ preview }: { preview: Preview }) => {
  const manifest = preview.manifest;
  if (!manifest) {
    return null;
  }
  const rows: [string, React.ReactNode][] = [
    ["Exported", `${formatDate(manifest.createdUtc)}${manifest.createdBy ? ` by ${manifest.createdBy}` : ""}`],
    ["Source", manifest.sourceHost || "—"],
    ["Xperience", manifest.xperienceVersion],
    [
      "Content types",
      manifest.contentTypes.length === 0
        ? "None (reusable field schemas only)"
        : manifest.contentTypes.map((t) => t.displayName || t.codeName).join(", "),
    ],
    [
      "Reusable field schemas",
      manifest.options.reusableFieldSchemas ? (manifest.reusableFieldSchemas.map((s) => s.name).join(", ") || "Included (none defined)") : "Not included",
    ],
    [
      "Also included",
      [manifest.options.channelBindings ? "channels" : "", manifest.options.allowedChildTypes ? "allowed child types" : ""].filter(Boolean).join(", ") || "—",
    ],
    ["SHA-256", <code style={{ fontSize: 12, wordBreak: "break-all" }}>{preview.packageHash}</code>],
  ];
  return (
    <table data-testid="preview-manifest" style={tableStyle}>
      <tbody>
        {rows.map(([label, value], i) => (
          <tr key={label}>
            <td style={{ ...tdStyle, ...mutedStyle, width: 200, borderTop: i === 0 ? "none" : tdStyle.borderTop }}>{label}</td>
            <td style={{ ...tdStyle, borderTop: i === 0 ? "none" : tdStyle.borderTop }}>{value}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
};

// ---------- Step 2: review ----------

type StatusFilter = "All" | "New" | "Changed" | "Unchanged" | "Conflict";
type ChangeFilter = "All" | "Added" | "Modified" | "Removed" | "Renamed" | "DataLoss" | "MayFail";

const countKind = (changes: Change[], kind: string) => changes.filter((c) => c.kind === kind).length;

const ChangesTable = ({ changes, showOwner }: { changes: Change[]; showOwner: boolean }) => (
  <table style={tableStyle} data-testid="changes-table">
    <thead>
      <tr>
        {showOwner && <th style={thStyle}>Object</th>}
        <th style={thStyle}>Change</th>
        <th style={thStyle}>What</th>
        <th style={thStyle}>Name</th>
        <th style={thStyle}>Details</th>
        <th style={thStyle}>Impact</th>
      </tr>
    </thead>
    <tbody>
      {changes.map((c, i) => (
        <tr key={i} style={{ background: c.dataLoss ? colors.errorBackground : c.mayFail ? colors.warningBackground : undefined }}>
          {showOwner && <td style={tdStyle}>{c.owner}</td>}
          <td style={{ ...tdStyle, whiteSpace: "nowrap" }}>
            <code style={{ marginRight: 6 }}>{changeSymbol(c.kind)}</code>
            {c.kind}
          </td>
          <td style={{ ...tdStyle, whiteSpace: "nowrap" }}>{c.target}</td>
          <td style={{ ...tdStyle, fontWeight: 600 }}>{c.name}</td>
          <td style={{ ...tdStyle, color: c.dataLoss ? colors.error : c.mayFail ? colors.warning : colors.text }}>{c.detail}</td>
          <td style={tdStyle}>
            <ImpactPill dataLoss={c.dataLoss} mayFail={c.mayFail} safe={c.kind === "Modified"} />
          </td>
        </tr>
      ))}
    </tbody>
  </table>
);

const ObjectsGrid = ({ items }: { items: PreviewItem[] }) => {
  const [filter, setFilter] = useState<StatusFilter>("All");
  const [expanded, setExpanded] = useState<Set<string>>(
    () => new Set(items.length <= 10 ? items.filter((i) => i.changes.length > 0).map((i) => `${i.kind}|${i.name}`) : []),
  );
  const count = (status: string) => items.filter((i) => i.status === status).length;
  const visible = items.filter((i) => filter === "All" || i.status === filter);
  const toggle = (key: string) =>
    setExpanded((current) => {
      const next = new Set(current);
      if (next.has(key)) {
        next.delete(key);
      } else {
        next.add(key);
      }
      return next;
    });

  const options: { value: StatusFilter; label: string; count: number }[] = [
    { value: "All", label: "All", count: items.length },
    { value: "New", label: "New", count: count("New") },
    { value: "Changed", label: "Changed", count: count("Changed") },
    { value: "Unchanged", label: "Unchanged", count: count("Unchanged") },
    { value: "Conflict", label: "Conflicts", count: count("Conflict") },
  ];

  return (
    <Stack spacing={Spacing.S}>
      <div style={{ display: "flex", justifyContent: "space-between", alignItems: "flex-end", gap: 12, flexWrap: "wrap" }}>
        <FilterTabs testId="status-filter" options={options.filter((o) => o.value === "All" || o.count > 0)} value={filter} onChange={setFilter} />
        <div style={{ display: "flex", gap: 8 }}>
          <Button
            label="Expand all"
            color={ButtonColor.Tertiary}
            onClick={() => setExpanded(new Set(items.filter((i) => i.changes.length > 0).map((i) => `${i.kind}|${i.name}`)))}
          />
          <Button label="Collapse all" color={ButtonColor.Tertiary} onClick={() => setExpanded(new Set())} />
        </div>
      </div>
      <div style={{ border: `1px solid ${colors.border}`, borderRadius: 8, overflowX: "auto", background: "#fff" }}>
        <table style={tableStyle} data-testid="preview-items">
          <thead>
            <tr>
              <th style={{ ...thStyle, width: 24 }} />
              <th style={thStyle}>Status</th>
              <th style={thStyle}>Name</th>
              <th style={thStyle}>Type</th>
              <th style={{ ...thStyle, textAlign: "right" }}>Added</th>
              <th style={{ ...thStyle, textAlign: "right" }}>Modified</th>
              <th style={{ ...thStyle, textAlign: "right" }}>Removed</th>
              <th style={thStyle}>Impact</th>
            </tr>
          </thead>
          <tbody>
            {visible.length === 0 && (
              <tr>
                <td style={{ ...tdStyle, ...mutedStyle }} colSpan={8}>
                  No objects with this status.
                </td>
              </tr>
            )}
            {visible.map((item) => {
              const key = `${item.kind}|${item.name}`;
              const open = expanded.has(key);
              const canOpen = item.changes.length > 0;
              return (
                <React.Fragment key={key}>
                  <tr
                    data-testid="object-row"
                    onClick={canOpen ? () => toggle(key) : undefined}
                    style={{ cursor: canOpen ? "pointer" : "default", background: open ? "#f7f7f9" : undefined }}
                  >
                    <td style={{ ...tdStyle, ...mutedStyle }}>{canOpen ? (open ? "▾" : "▸") : ""}</td>
                    <td style={tdStyle}>
                      <Badge status={item.status} />
                    </td>
                    <td style={tdStyle}>
                      <div style={{ fontWeight: 600 }}>{item.displayName || item.name}</div>
                      {item.displayName && item.displayName !== item.name && <div style={{ ...mutedStyle, fontSize: 12 }}>{item.name}</div>}
                    </td>
                    <td style={{ ...tdStyle, ...mutedStyle }}>{typeLabel(item)}</td>
                    <td style={numberStyle}>{countKind(item.changes, "Added") || "—"}</td>
                    <td style={numberStyle}>{countKind(item.changes, "Modified") + countKind(item.changes, "Renamed") || "—"}</td>
                    <td style={numberStyle}>{countKind(item.changes, "Removed") || "—"}</td>
                    <td style={tdStyle}>
                      {item.changes.length === 0 ? (
                        <span style={mutedStyle}>{item.status === "Unchanged" ? "Identical, skipped" : "—"}</span>
                      ) : (
                        <ImpactPill dataLoss={item.changes.some((c) => c.dataLoss)} mayFail={item.changes.some((c) => c.mayFail)} safe />
                      )}
                    </td>
                  </tr>
                  {open && (
                    <tr>
                      <td style={{ ...tdStyle, borderTop: "none", padding: "0 10px 12px 40px" }} colSpan={8}>
                        <ChangesTable changes={item.changes} showOwner={false} />
                      </td>
                    </tr>
                  )}
                </React.Fragment>
              );
            })}
          </tbody>
        </table>
      </div>
    </Stack>
  );
};

const AllChangesGrid = ({ items }: { items: PreviewItem[] }) => {
  const [filter, setFilter] = useState<ChangeFilter>("All");
  const changes = items.flatMap((item) => item.changes.map((c) => ({ ...c, owner: item.displayName || item.name })));
  const matches = (c: Change, f: ChangeFilter) =>
    f === "All" || (f === "DataLoss" ? c.dataLoss : f === "MayFail" ? c.mayFail && !c.dataLoss : c.kind === f);
  const options: { value: ChangeFilter; label: string; count: number }[] = (
    [
      ["All", "All"],
      ["Added", "Added"],
      ["Modified", "Modified"],
      ["Removed", "Removed"],
      ["Renamed", "Renamed"],
      ["DataLoss", "Data loss"],
      ["MayFail", "May fail"],
    ] as [ChangeFilter, string][]
  ).map(([value, label]) => ({ value, label, count: changes.filter((c) => matches(c, value)).length }));
  const visible = changes.filter((c) => matches(c, filter));

  return (
    <Stack spacing={Spacing.S}>
      <FilterTabs testId="change-filter" options={options.filter((o) => o.value === "All" || o.count > 0)} value={filter} onChange={setFilter} />
      <div style={{ border: `1px solid ${colors.border}`, borderRadius: 8, overflowX: "auto", background: "#fff" }}>
        {visible.length === 0 ? (
          <div style={{ padding: 12, ...mutedStyle }}>No changes: everything in the package matches this instance.</div>
        ) : (
          <ChangesTable changes={visible} showOwner />
        )}
      </div>
    </Stack>
  );
};

const ReviewStep = ({
  preview,
  comparedAt,
  acknowledged,
  setAcknowledged,
  busy,
}: {
  preview: Preview;
  comparedAt: Date | null;
  acknowledged: boolean;
  setAcknowledged: (value: boolean) => void;
  busy: boolean;
}) => {
  const [view, setView] = useState<"objects" | "changes">("objects");
  const conflicts = preview.items.filter((i) => i.status === "Conflict").length;
  const allChanges = preview.items.flatMap((i) => i.changes);
  const mayFail = allChanges.filter((c) => c.mayFail && !c.dataLoss).length;
  const dataLoss = preview.dataLoss;

  return (
    <Stack spacing={Spacing.L}>
      <Stack spacing={Spacing.S}>
        <Headline size={HeadlineSize.M}>Review before importing</Headline>
        <div>
          This is what the import will do. Nothing was changed yet.{comparedAt ? ` Compared with this instance ${comparedAt.toLocaleString()}.` : ""}
        </div>
      </Stack>

      <Cards testId="preview-counts">
        <SummaryCard label="New" value={preview.newCount} note="will be created" color={colors.new} testId="count-new" />
        <SummaryCard label="To change" value={preview.changedCount} note="will be updated" color={colors.changed} testId="count-changed" />
        <SummaryCard label="No changes" value={preview.unchangedCount} note="identical, skipped" color={colors.unchanged} testId="count-unchanged" />
        <SummaryCard label="Conflicts" value={conflicts} note="block the import" color={colors.conflict} testId="count-conflict" />
      </Cards>

      {(allChanges.length > 0 || mayFail > 0 || dataLoss.length > 0) && (
        <div style={{ display: "flex", gap: 20, flexWrap: "wrap" }} data-testid="change-totals">
          <span>
            <strong>{countKind(allChanges, "Added")}</strong> added
          </span>
          <span>
            <strong>{countKind(allChanges, "Modified") + countKind(allChanges, "Renamed")}</strong> modified
          </span>
          <span>
            <strong>{countKind(allChanges, "Removed")}</strong> removed
          </span>
          {mayFail > 0 && (
            <span style={{ color: colors.warning }}>
              <strong>{mayFail}</strong> may fail
            </span>
          )}
          {dataLoss.length > 0 && (
            <span style={{ color: colors.error }}>
              <strong>{dataLoss.length}</strong> with data loss
            </span>
          )}
        </div>
      )}

      {preview.errors.length > 0 && (
        <Stack spacing={Spacing.S}>
          <strong style={{ color: colors.error }}>These problems block the import:</strong>
          <MessageList messages={preview.errors} tone="error" />
        </Stack>
      )}
      {preview.warnings.length > 0 && (
        <Stack spacing={Spacing.S}>
          <strong style={{ color: colors.warning }}>Check before importing:</strong>
          <MessageList messages={preview.warnings} tone="warning" />
        </Stack>
      )}

      {preview.items.length > 0 && (
        <div style={panelStyle}>
          <Stack spacing={Spacing.M}>
            <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", gap: 12, flexWrap: "wrap" }}>
              <Headline size={HeadlineSize.S}>{view === "objects" ? "Objects in the package" : "All changes"}</Headline>
              <FilterTabs
                testId="review-view"
                options={[
                  { value: "objects", label: "By object" },
                  { value: "changes", label: "All changes", count: allChanges.length },
                ]}
                value={view}
                onChange={setView}
              />
            </div>
            {view === "objects" ? <ObjectsGrid items={preview.items} /> : <AllChangesGrid items={preview.items} />}
          </Stack>
        </div>
      )}

      {preview.canApply && dataLoss.length > 0 && (
        <div data-testid="data-loss" style={{ border: `2px solid ${colors.error}`, background: colors.errorBackground, borderRadius: 8, padding: "12px 16px" }}>
          <Stack spacing={Spacing.S}>
            <strong style={{ color: colors.error }}>This import deletes or converts data in {plural(dataLoss.length, "place")}:</strong>
            <ul style={{ margin: 0, paddingLeft: 18, color: colors.error }}>
              {dataLoss.map((d, i) => (
                <li key={i}>
                  {d.owner ? `${d.owner}: ` : ""}
                  {d.target} <strong>{d.name}</strong>
                  {d.detail ? `: ${d.detail}` : ""}
                </li>
              ))}
            </ul>
            <div style={{ color: colors.error }}>Existing values in these fields can't be recovered without a database backup.</div>
            <Checkbox
              label="I understand that this data will be lost"
              checked={acknowledged}
              disabled={busy}
              onChange={(_e: React.ChangeEvent<HTMLInputElement>, checked: boolean) => setAcknowledged(checked)}
            />
          </Stack>
        </div>
      )}
    </Stack>
  );
};

// ---------- Step 3: results ----------

type LogFilter = "All" | LogEntry["level"];

const logColor: Record<LogEntry["level"], string> = { Info: colors.muted, Warning: colors.warning, Error: colors.error };

const buildLogText = (result: ImportResult, file: PackageFile | null): string => {
  const header = [
    "Content model import",
    `File: ${file?.name ?? "—"}${file ? ` (${formatSize(file.size)})` : ""}`,
    `SHA-256: ${result.preview?.packageHash ?? "—"}`,
    `Started: ${result.startedUtc ?? "—"} (UTC), took ${(result.durationMs / 1000).toFixed(1)} s`,
    `Result: ${result.success ? (result.verified ? "imported and verified" : "imported, not verified") : "failed"}`,
    "",
    "Objects:",
    ...result.items.map((i) => `  ${statusLabel(i.outcome).padEnd(13)} ${i.kind}: ${i.name}`),
    "",
    "Log:",
  ];
  return [...header, ...result.log.map((l) => `  [${l.level}] ${l.message}`)].join("\n");
};

const ResultsStep = ({ result, file }: { result: ImportResult; file: PackageFile | null }) => {
  const [logFilter, setLogFilter] = useState<LogFilter>("All");
  const outcomes = (outcome: ItemResult["outcome"]) => result.items.filter((i) => i.outcome === outcome).length;
  const created = outcomes("Created");
  const updated = outcomes("Updated");
  const skipped = outcomes("Skipped");
  const failed = outcomes("Failed") + outcomes("NotVerified");
  const logCount = (level: LogEntry["level"]) => result.log.filter((l) => l.level === level).length;
  const visibleLog = result.log.filter((l) => logFilter === "All" || l.level === logFilter);

  const title = !result.success ? "Import failed" : result.verified ? "Import completed" : "Import completed with warnings";
  const titleColor = !result.success ? colors.error : result.verified ? colors.success : colors.warning;

  return (
    <Stack spacing={Spacing.L}>
      <Stack spacing={Spacing.S}>
        <Headline size={HeadlineSize.M}>
          <span style={{ color: titleColor }} data-testid="results-title">
            {title}
          </span>
        </Headline>
        {result.success && (
          <div style={{ color: colors.success }} data-testid="import-success">
            Imported. {result.verified ? "Verified: this instance now matches the package." : "Verification found differences; check the log."}
          </div>
        )}
        {!result.success && result.items.length > 0 && (
          <div data-testid="import-failed">
            {created + updated > 0
              ? `${plural(created + updated, "object")} were imported before the error; the ones marked Failed weren't changed.`
              : "Nothing was changed: the objects that failed were rolled back."}
          </div>
        )}
        <div style={mutedStyle}>
          {file ? `${file.name} · ` : ""}
          {result.startedUtc ? `started ${formatDate(result.startedUtc)} · ` : ""}took {(result.durationMs / 1000).toFixed(1)} s
        </div>
      </Stack>

      {result.items.length > 0 && (
        <Cards testId="result-counts">
          <SummaryCard label="Created" value={created} note="new objects" color={colors.new} testId="result-created" />
          <SummaryCard label="Updated" value={updated} note="changed objects" color={colors.changed} testId="result-updated" />
          <SummaryCard label="Skipped" value={skipped} note="already identical" color={colors.unchanged} testId="result-skipped" />
          <SummaryCard label="Failed" value={failed} note="not imported or not verified" color={colors.error} testId="result-failed" />
        </Cards>
      )}

      <MessageList messages={result.errors} tone="error" />
      <MessageList messages={result.warnings} tone="warning" />

      {result.items.length > 0 && (
        <div style={panelStyle}>
          <Stack spacing={Spacing.M}>
            <Headline size={HeadlineSize.S}>Expected and imported</Headline>
            <div style={{ overflowX: "auto" }}>
              <table style={tableStyle} data-testid="result-items">
                <thead>
                  <tr>
                    <th style={thStyle}>Name</th>
                    <th style={thStyle}>Type</th>
                    <th style={thStyle}>Expected</th>
                    <th style={thStyle}>Result</th>
                    <th style={{ ...thStyle, textAlign: "right" }}>Changes</th>
                  </tr>
                </thead>
                <tbody>
                  {result.items.map((item) => (
                    <tr key={`${item.kind}|${item.name}`} data-testid="result-row">
                      <td style={tdStyle}>
                        <div style={{ fontWeight: 600 }}>{item.displayName || item.name}</div>
                        {item.displayName && item.displayName !== item.name && <div style={{ ...mutedStyle, fontSize: 12 }}>{item.name}</div>}
                      </td>
                      <td style={{ ...tdStyle, ...mutedStyle }}>{typeLabel(item)}</td>
                      <td style={tdStyle}>{plannedLabel(item.planned)}</td>
                      <td style={tdStyle}>
                        <Badge status={item.outcome} />
                      </td>
                      <td style={numberStyle}>{item.changeCount || "—"}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Stack>
        </div>
      )}

      <div style={panelStyle}>
        <Stack spacing={Spacing.M}>
          <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", gap: 12, flexWrap: "wrap" }}>
            <Headline size={HeadlineSize.S}>Log</Headline>
            <Button label="Download log" color={ButtonColor.Secondary} onClick={() => downloadText("content-model-import-log.txt", buildLogText(result, file))} />
          </div>
          <FilterTabs
            testId="log-filter"
            options={[
              { value: "All" as LogFilter, label: "All", count: result.log.length },
              { value: "Info" as LogFilter, label: "Info", count: logCount("Info") },
              { value: "Warning" as LogFilter, label: "Warnings", count: logCount("Warning") },
              { value: "Error" as LogFilter, label: "Errors", count: logCount("Error") },
            ]}
            value={logFilter}
            onChange={setLogFilter}
          />
          <div data-testid="log" style={{ maxHeight: 420, overflow: "auto", border: `1px solid ${colors.border}`, borderRadius: 6, background: "#fafafb" }}>
            {visibleLog.length === 0 && <div style={{ padding: 10, ...mutedStyle }}>No entries.</div>}
            {visibleLog.map((entry, i) => (
              <div
                key={i}
                data-testid={`log-${entry.level}`}
                style={{ display: "flex", gap: 10, padding: "4px 10px", borderTop: i === 0 ? "none" : `1px solid ${colors.border}`, fontSize: 13 }}
              >
                <span style={{ color: logColor[entry.level], fontWeight: 600, minWidth: 64 }}>{entry.level}</span>
                <span style={{ color: entry.level === "Info" ? colors.text : logColor[entry.level], whiteSpace: "pre-wrap", wordBreak: "break-word" }}>
                  {entry.message}
                </span>
              </div>
            ))}
          </div>
          <div style={mutedStyle}>
            The import is also recorded in the Event log (source {EVENT_SOURCE}), with the full error details when it fails.
          </div>
        </Stack>
      </div>
    </Stack>
  );
};

// ---------- Page ----------

export const ContentModelImportTemplate = (props: ContentModelImportTemplateProps | null) => {
  const fileInput = useRef<HTMLInputElement>(null);
  const [step, setStep] = useState<Step>("package");
  const [file, setFile] = useState<PackageFile | null>(null);
  const [fileError, setFileError] = useState<string | null>(null);
  const [preview, setPreview] = useState<Preview | null>(null);
  const [comparedAt, setComparedAt] = useState<Date | null>(null);
  const [acknowledged, setAcknowledged] = useState(false);
  const [busy, setBusy] = useState(false);
  const [dragging, setDragging] = useState(false);
  const [result, setResult] = useState<ImportResult | null>(null);

  const previewCommand = usePageCommand<Preview, ImportArguments>("Preview", {
    after: (response) => {
      setPreview(response ?? null);
      setComparedAt(new Date());
    },
  });
  const importCommand = usePageCommand<ImportResult, ImportArguments>("Import", {
    after: (response) => {
      if (response) {
        setResult(response);
        setStep("results");
      }
    },
  });

  if (!props) {
    return null;
  }

  const canUse = props.isConfigured && props.importEnabled && props.isAdministrator;
  const dataLoss = preview?.dataLoss ?? [];
  const hasChanges = (preview?.newCount ?? 0) + (preview?.changedCount ?? 0) > 0;
  const canReview = !!file && !!preview && preview.items.length > 0 && !busy;
  const canImport = !!file && !!preview?.canApply && hasChanges && (dataLoss.length === 0 || acknowledged) && !busy;

  const startOver = () => {
    setStep("package");
    setFile(null);
    setFileError(null);
    setPreview(null);
    setComparedAt(null);
    setAcknowledged(false);
    setResult(null);
  };

  const handleFile = async (chosen: File | undefined) => {
    startOver();
    if (!chosen) {
      return;
    }
    if (!chosen.name.toLowerCase().endsWith(".zip")) {
      setFileError(`${chosen.name} isn't a .zip file. Choose a package exported from the Export page.`);
      return;
    }
    if (chosen.size > props.maxPackageSizeMB * 1024 * 1024) {
      setFileError(`The file is ${formatSize(chosen.size)}; the limit is ${props.maxPackageSizeMB} MB.`);
      return;
    }
    const base64 = await readAsBase64(chosen);
    setFile({ name: chosen.name, size: chosen.size, base64 });
    setBusy(true);
    try {
      await previewCommand.execute({ fileName: chosen.name, packageBase64: base64, acknowledgedDataLoss: [] });
    } finally {
      setBusy(false);
    }
  };

  const onFileChosen = async (event: React.ChangeEvent<HTMLInputElement>) => {
    const chosen = event.target.files?.[0];
    event.target.value = "";
    await handleFile(chosen);
  };

  const onDrop = async (event: React.DragEvent<HTMLDivElement>) => {
    event.preventDefault();
    setDragging(false);
    if (!busy) {
      await handleFile(event.dataTransfer.files?.[0]);
    }
  };

  const runImport = async () => {
    if (!file) {
      return;
    }
    setBusy(true);
    try {
      await importCommand.execute({
        fileName: file.name,
        packageBase64: file.base64,
        acknowledgedDataLoss: acknowledged ? dataLoss.map((d) => d.dataLossKey ?? "").filter((k) => k) : [],
      });
    } finally {
      setBusy(false);
    }
  };

  const footer = (children: React.ReactNode) => (
    <div style={{ display: "flex", gap: 12, alignItems: "center", flexWrap: "wrap", paddingTop: 4 }}>{children}</div>
  );

  return (
    <div style={pageStyle}>
      <Stack spacing={Spacing.XL}>
        <Stack spacing={Spacing.S}>
          <Headline size={HeadlineSize.L}>Import content model</Headline>
          <div style={{ color: colors.muted }}>
            Apply a content model package exported from another instance running Xperience {props.xperienceVersion}. You review every change before
            anything is written. Unchanged content types and schemas are skipped, and content items are never touched.
          </div>
        </Stack>

        {!props.isConfigured && (
          <Callout
            type={CalloutType.FriendlyWarning}
            placement={CalloutPlacementType.OnDesk}
            headline="Not set up"
            subheadline="Call builder.Services.AddXperienceCommunityAdminExtensions() in Program.cs to use this page."
          />
        )}
        {props.isConfigured && !props.importEnabled && (
          <Callout
            type={CalloutType.QuickTip}
            placement={CalloutPlacementType.OnDesk}
            headline="Import is disabled"
            subheadline="Import is disabled on this instance (ContentModel.ImportEnabled)."
          />
        )}
        {props.isConfigured && props.importEnabled && !props.isAdministrator && (
          <Callout
            type={CalloutType.FriendlyWarning}
            placement={CalloutPlacementType.OnDesk}
            headline="Administrators only"
            subheadline="Only administrators can import content model packages."
          />
        )}

        {canUse && (
          <>
            <Stepper step={step} />

            {step === "package" && (
              <Stack spacing={Spacing.L}>
                <Stack spacing={Spacing.S}>
                  <Headline size={HeadlineSize.M}>Choose a package</Headline>
                  <div>The package is checked and compared with this instance. Nothing is changed until you confirm the import in the next step.</div>
                </Stack>

                <input
                  ref={fileInput}
                  type="file"
                  accept=".zip,application/zip"
                  style={{ display: "none" }}
                  onChange={onFileChosen}
                  data-testid="package-file"
                />
                <div
                  data-testid="drop-zone"
                  onDragOver={(e) => {
                    e.preventDefault();
                    setDragging(true);
                  }}
                  onDragLeave={() => setDragging(false)}
                  onDrop={onDrop}
                  style={{
                    ...panelStyle,
                    border: `2px dashed ${dragging ? colors.changed : colors.border}`,
                    background: dragging ? "#eef3fc" : "#fff",
                    padding: "20px 16px",
                  }}
                >
                  <Stack spacing={Spacing.M}>
                    <div style={{ display: "flex", gap: 12, alignItems: "center", flexWrap: "wrap" }}>
                      <Button
                        label={file ? "Choose another package" : "Choose package (.zip)"}
                        color={ButtonColor.Secondary}
                        disabled={busy}
                        onClick={() => fileInput.current?.click()}
                      />
                      {file ? (
                        <span>
                          <span style={{ fontWeight: 600 }}>{file.name}</span> <span style={mutedStyle}>({formatSize(file.size)})</span>
                        </span>
                      ) : (
                        <span style={mutedStyle}>or drop it here</span>
                      )}
                      {busy && <span style={mutedStyle}>Checking the package and comparing it with this instance…</span>}
                    </div>
                    <div style={mutedStyle}>A .zip package from the Export page. Maximum size: {props.maxPackageSizeMB} MB.</div>
                  </Stack>
                </div>

                {fileError && <MessageList messages={[fileError]} tone="error" />}

                {preview && (
                  <div style={panelStyle}>
                    <Stack spacing={Spacing.M}>
                      <Headline size={HeadlineSize.S}>Validation</Headline>
                      {preview.checks.length > 0 ? <ChecksList checks={preview.checks} /> : <MessageList messages={preview.errors} tone="error" />}
                      {preview.items.length > 0 ? (
                        <div data-testid="package-valid" style={{ color: preview.errors.length > 0 ? colors.warning : colors.success }}>
                          {preview.errors.length > 0
                            ? "The package is valid, but some objects conflict with this instance. Continue to the review to see them."
                            : `The package is valid: ${preview.newCount} new, ${preview.changedCount} changed and ${preview.unchangedCount} unchanged object(s).`}
                        </div>
                      ) : (
                        <div data-testid="package-invalid" style={{ color: colors.error }}>
                          This package can't be imported. Fix the problem above and choose the package again.
                        </div>
                      )}
                    </Stack>
                  </div>
                )}

                {preview?.manifest && (
                  <div style={panelStyle}>
                    <Stack spacing={Spacing.M}>
                      <Headline size={HeadlineSize.S}>Package</Headline>
                      <PackageSummary preview={preview} />
                    </Stack>
                  </div>
                )}

                {footer(
                  <span data-testid="wizard-next">
                    <Button label="Next: review" color={ButtonColor.Primary} disabled={!canReview} onClick={() => setStep("review")} />
                  </span>,
                )}
              </Stack>
            )}

            {step === "review" && preview && (
              <Stack spacing={Spacing.L}>
                <ReviewStep preview={preview} comparedAt={comparedAt} acknowledged={acknowledged} setAcknowledged={setAcknowledged} busy={busy} />
                {busy && <div style={mutedStyle}>Importing… this can take a minute. Stay on this page.</div>}
                {footer(
                  <>
                    <span data-testid="wizard-back">
                      <Button label="Back" color={ButtonColor.Secondary} disabled={busy} onClick={() => setStep("package")} />
                    </span>
                    <span data-testid="import-button">
                      <Button
                        label={hasChanges ? `Import ${preview.newCount} new and ${preview.changedCount} changed` : "Import"}
                        color={ButtonColor.Primary}
                        destructive={dataLoss.length > 0}
                        disabled={!canImport}
                        inProgress={busy}
                        onClick={runImport}
                      />
                    </span>
                  </>,
                )}
              </Stack>
            )}

            {step === "results" && result && (
              <Stack spacing={Spacing.L}>
                <ResultsStep result={result} file={file} />
                {footer(
                  <span data-testid="wizard-restart">
                    <Button label="Import another package" color={ButtonColor.Primary} onClick={startOver} />
                  </span>,
                )}
              </Stack>
            )}
          </>
        )}
      </Stack>
    </div>
  );
};
