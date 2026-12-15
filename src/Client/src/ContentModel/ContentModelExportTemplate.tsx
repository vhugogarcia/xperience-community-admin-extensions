import React, { useMemo, useState } from "react";
import { usePageCommand } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Checkbox,
  Headline,
  HeadlineSize,
  Input,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import { colors, ExportOptions, Manifest, MessageList, pageStyle, panelStyle } from "./shared";

interface ContentTypeItem {
  name: string;
  displayName?: string | null;
  type?: string | null;
  usesSchemas: boolean;
}

interface ContentModelExportTemplateProps {
  isConfigured: boolean;
  exportEnabled: boolean;
  xperienceVersion?: string | null;
  contentTypes: ContentTypeItem[];
  reusableFieldSchemas: string[];
}

interface ExportResult {
  success: boolean;
  fileName?: string | null;
  packageBase64?: string | null;
  manifest?: Manifest | null;
  errors: string[];
  warnings: string[];
}

interface ExportArguments {
  contentTypes: string[];
  options: ExportOptions;
}

const TYPE_ORDER = ["Website", "Reusable", "Headless", "Email"];

const downloadBase64 = (base64: string, fileName: string) => {
  const binary = atob(base64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) {
    bytes[i] = binary.charCodeAt(i);
  }
  const url = URL.createObjectURL(new Blob([bytes], { type: "application/zip" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
};

export const ContentModelExportTemplate = (props: ContentModelExportTemplateProps | null) => {
  const [search, setSearch] = useState("");
  const [typeFilter, setTypeFilter] = useState<string | null>(null);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [options, setOptions] = useState<ExportOptions>({
    reusableFieldSchemas: true,
    channelBindings: true,
    allowedChildTypes: true,
  });
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<ExportResult | null>(null);

  const exportCommand = usePageCommand<ExportResult, ExportArguments>("Export", {
    after: (response) => {
      setResult(response ?? null);
      if (response?.success && response.packageBase64 && response.fileName) {
        downloadBase64(response.packageBase64, response.fileName);
      }
    },
  });

  const contentTypes = props?.contentTypes ?? [];
  const rank = (type: string) => (TYPE_ORDER.includes(type) ? TYPE_ORDER.indexOf(type) : TYPE_ORDER.length);
  const types = useMemo(
    () => [...new Set(contentTypes.map((t) => t.type || "Other"))].sort((a, b) => rank(a) - rank(b) || a.localeCompare(b)),
    [contentTypes]
  );

  const groups = useMemo(() => {
    const term = search.trim().toLowerCase();
    const visible = contentTypes.filter(
      (t) =>
        (!typeFilter || (t.type || "Other") === typeFilter) &&
        (!term || t.name.toLowerCase().includes(term) || (t.displayName ?? "").toLowerCase().includes(term))
    );
    const byType = new Map<string, ContentTypeItem[]>();
    visible.forEach((t) => {
      const key = t.type || "Other";
      byType.set(key, [...(byType.get(key) ?? []), t]);
    });
    return [...byType.entries()].sort(([a], [b]) => rank(a) - rank(b) || a.localeCompare(b));
  }, [contentTypes, search, typeFilter]);

  if (!props) {
    return null;
  }

  const visibleNames = groups.flatMap(([, items]) => items.map((t) => t.name));
  const selectedTypes = contentTypes.filter((t) => selected.has(t.name));
  const selectedUseSchemas = selectedTypes.some((t) => t.usesSchemas);
  const schemasOnly = selected.size === 0 && options.reusableFieldSchemas;
  const canExport = (selected.size > 0 || options.reusableFieldSchemas) && !busy;

  const toggle = (name: string, checked: boolean) =>
    setSelected((current) => {
      const next = new Set(current);
      if (checked) {
        next.add(name);
      } else {
        next.delete(name);
      }
      return next;
    });

  const runExport = async () => {
    setBusy(true);
    setResult(null);
    try {
      await exportCommand.execute({ contentTypes: [...selected], options });
    } finally {
      setBusy(false);
    }
  };

  const exportLabel = schemasOnly
    ? "Export reusable field schemas only"
    : `Export ${selected.size} content type${selected.size === 1 ? "" : "s"}${options.reusableFieldSchemas ? " + schemas" : ""}`;

  return (
    <div style={pageStyle}>
      <Stack spacing={Spacing.XL}>
        <Stack spacing={Spacing.S}>
          <Headline size={HeadlineSize.L}>Export content model</Headline>
          <div style={{ color: colors.muted }}>
            Download content type definitions and reusable field schemas as a package, to import it on another instance running
            Xperience {props.xperienceVersion}. Content items are never exported.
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
        {props.isConfigured && !props.exportEnabled && (
          <Callout
            type={CalloutType.QuickTip}
            placement={CalloutPlacementType.OnDesk}
            headline="Export is disabled"
            subheadline="Export is disabled on this instance (ContentModel.ExportEnabled)."
          />
        )}

        {props.isConfigured && props.exportEnabled && (
          <div style={{ display: "grid", gridTemplateColumns: "minmax(0, 2fr) minmax(280px, 1fr)", gap: 24, alignItems: "start" }}>
            {/* Content type selection */}
            <div style={panelStyle}>
              <Stack spacing={Spacing.L}>
                <Headline size={HeadlineSize.M}>Content types</Headline>
                <Input
                  label="Filter"
                  placeholder="Name or code name"
                  value={search}
                  onChange={(e: React.ChangeEvent<HTMLInputElement>) => setSearch(e.target.value)}
                />
                <div style={{ display: "flex", gap: 8, flexWrap: "wrap" }}>
                  <Button
                    label="All types"
                    size={ButtonSize.S}
                    color={typeFilter === null ? ButtonColor.Primary : ButtonColor.Secondary}
                    onClick={() => setTypeFilter(null)}
                  />
                  {types.map((t) => (
                    <Button
                      key={t}
                      label={t}
                      size={ButtonSize.S}
                      color={typeFilter === t ? ButtonColor.Primary : ButtonColor.Secondary}
                      onClick={() => setTypeFilter(t)}
                    />
                  ))}
                </div>
                <div style={{ display: "flex", gap: 8 }}>
                  <Button
                    label={`Select visible (${visibleNames.length})`}
                    size={ButtonSize.S}
                    color={ButtonColor.Tertiary}
                    onClick={() => setSelected((c) => new Set([...c, ...visibleNames]))}
                  />
                  <Button label="Clear selection" size={ButtonSize.S} color={ButtonColor.Tertiary} onClick={() => setSelected(new Set())} />
                </div>
                <div style={{ maxHeight: "55vh", overflowY: "auto", border: `1px solid ${colors.border}`, borderRadius: 8, padding: "8px 12px" }}>
                  {groups.length === 0 && <div style={{ color: colors.muted }}>No content types match the filter.</div>}
                  {groups.map(([type, items]) => (
                    <div key={type} style={{ marginBottom: 12 }}>
                      <div style={{ fontWeight: 600, color: colors.muted, margin: "4px 0" }}>{type}</div>
                      {items.map((t) => (
                        <div key={t.name} style={{ padding: "2px 0" }}>
                          <Checkbox
                            label={`${t.displayName || t.name}  (${t.name})${t.usesSchemas ? "  · uses schemas" : ""}`}
                            checked={selected.has(t.name)}
                            onChange={(_e: React.ChangeEvent<HTMLInputElement>, checked: boolean) => toggle(t.name, checked)}
                          />
                        </div>
                      ))}
                    </div>
                  ))}
                </div>
              </Stack>
            </div>

            {/* Options and summary */}
            <div style={{ ...panelStyle, position: "sticky", top: 16 }}>
              <Stack spacing={Spacing.L}>
                <Headline size={HeadlineSize.M}>Package</Headline>
                <Stack spacing={Spacing.S}>
                  <Checkbox
                    label="Include reusable field schemas"
                    explanationText={
                      `Kentico stores all reusable field schemas together, so all of them are exported` +
                      (props.reusableFieldSchemas.length > 0 ? ` (${props.reusableFieldSchemas.join(", ")})` : "") +
                      ". On import they're applied only if they differ from the target." +
                      (selectedUseSchemas ? " Some selected content types use schemas." : "")
                    }
                    checked={options.reusableFieldSchemas}
                    onChange={(_e: React.ChangeEvent<HTMLInputElement>, checked: boolean) =>
                      setOptions({ ...options, reusableFieldSchemas: checked })
                    }
                  />
                  <Checkbox
                    label="Include channel bindings"
                    explanationText="The channels each content type is allowed in. The channels must exist on the target."
                    checked={options.channelBindings}
                    onChange={(_e: React.ChangeEvent<HTMLInputElement>, checked: boolean) => setOptions({ ...options, channelBindings: checked })}
                  />
                  <Checkbox
                    label="Include allowed child content types"
                    explanationText="Only bindings between the selected content types are exported."
                    checked={options.allowedChildTypes}
                    onChange={(_e: React.ChangeEvent<HTMLInputElement>, checked: boolean) =>
                      setOptions({ ...options, allowedChildTypes: checked })
                    }
                  />
                </Stack>

                <div style={{ color: colors.muted }}>
                  {selected.size === 0 ? (
                    options.reusableFieldSchemas ? (
                      "No content types selected: the package will contain the reusable field schemas only."
                    ) : (
                      "Select content types, or include the reusable field schemas."
                    )
                  ) : (
                    <>
                      Selected:{" "}
                      {selectedTypes
                        .map((t) => t.displayName || t.name)
                        .sort()
                        .join(", ")}
                    </>
                  )}
                </div>

                <Button
                  label={exportLabel}
                  color={ButtonColor.Primary}
                  disabled={!canExport}
                  inProgress={busy}
                  fillContainer
                  onClick={runExport}
                />

                {result && <MessageList messages={result.errors} tone="error" />}
                {result && <MessageList messages={result.warnings} tone="warning" />}
                {result?.success && result.manifest && (
                  <div style={{ color: colors.success }} data-testid="export-success">
                    Downloaded <strong>{result.fileName}</strong>: {result.manifest.contentTypes.length} content type(s)
                    {result.manifest.reusableFieldSchemas.length > 0
                      ? `, ${result.manifest.reusableFieldSchemas.length} reusable field schema(s)`
                      : ""}
                    . Commit it with the code that needs it, and import the same file on every target.
                  </div>
                )}
              </Stack>
            </div>
          </div>
        )}
      </Stack>
    </div>
  );
};
