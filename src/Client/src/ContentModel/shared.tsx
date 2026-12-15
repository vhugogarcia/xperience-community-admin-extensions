import React from "react";

// ---------- Server contracts (camelCase versions of the C# classes) ----------

export interface ExportOptions {
  reusableFieldSchemas: boolean;
  channelBindings: boolean;
  allowedChildTypes: boolean;
}

export interface Manifest {
  createdUtc: string;
  createdBy?: string | null;
  sourceHost?: string | null;
  xperienceVersion: string;
  extensionVersion?: string | null;
  contentTypes: { codeName: string; guid: string; displayName?: string | null; type?: string | null; fieldCount: number }[];
  reusableFieldSchemas: { name: string; guid: string }[];
  options: ExportOptions;
}

// ---------- Look ----------

export const colors = {
  text: "#151515",
  border: "#e1e1e6",
  muted: "#6b6b76",
  error: "#c0182a",
  errorBackground: "#fdecee",
  warning: "#8a5a00",
  warningBackground: "#fff6e0",
  success: "#0f7a3e",
  new: "#0f7a3e",
  changed: "#1d5fd1",
  unchanged: "#6b6b76",
  conflict: "#c0182a",
};

// The admin shell sets a red text colour on template content, so unstyled text stands out: set the admin's text colour.
export const pageStyle: React.CSSProperties = { padding: "1.5rem", width: "100%", boxSizing: "border-box", color: "#151515" };

export const panelStyle: React.CSSProperties = {
  border: `1px solid ${colors.border}`,
  borderRadius: 8,
  padding: "12px 16px",
  background: "#fff",
};

export const formatDate = (value?: string | null): string => (value ? new Date(value).toLocaleString() : "");

export const formatSize = (bytes: number): string =>
  bytes < 1024 ? `${bytes} B` : bytes < 1024 * 1024 ? `${(bytes / 1024).toFixed(1)} KB` : `${(bytes / 1024 / 1024).toFixed(1)} MB`;

export const MessageList = ({ messages, tone }: { messages: string[]; tone: "error" | "warning" }) =>
  messages.length === 0 ? null : (
    <div
      data-testid={`messages-${tone}`}
      style={{
        border: `1px solid ${tone === "error" ? colors.error : colors.warning}`,
        background: tone === "error" ? colors.errorBackground : colors.warningBackground,
        color: tone === "error" ? colors.error : colors.warning,
        borderRadius: 8,
        padding: "8px 12px",
      }}
    >
      <ul style={{ margin: 0, paddingLeft: 18 }}>
        {messages.map((m, i) => (
          <li key={i} style={{ margin: "2px 0" }}>
            {m}
          </li>
        ))}
      </ul>
    </div>
  );
