import { useState } from "react";
import type { Draft } from "@/lib/contracts";
import { request } from "@/lib/api";
import { diffText } from "@/lib/content-diff";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";

type Revision = {
  version: number;
  savedAt: string;
  origin: string;
  authorId?: string;
  title: string;
  shortDescription: string;
  longDescription: string;
  highlights: string[];
};

export function RevisionHistory({
  draft,
  busy,
  onCopy,
}: {
  draft: Pick<
    Draft,
    | "id"
    | "version"
    | "title"
    | "shortDescription"
    | "longDescription"
    | "highlights"
  >;
  busy: boolean;
  onCopy: (revision?: number) => void;
}) {
  const [revisions, setRevisions] = useState<Revision[]>();
  const [selected, setSelected] = useState<number>();
  const [error, setError] = useState("");
  const [loading, setLoading] = useState(false);
  async function load() {
    setLoading(true);
    setError("");
    try {
      const rows = await request<Revision[]>(
        `/api/drafts/${draft.id}/revisions`,
      );
      setRevisions(rows);
      setSelected(rows[0]?.version);
    } catch (error) {
      setError((error as Error).message);
    } finally {
      setLoading(false);
    }
  }
  const revision = revisions?.find((row) => row.version === selected);
  const fields = revision
    ? [
        ["Title", revision.title, draft.title],
        [
          "Short description",
          revision.shortDescription,
          draft.shortDescription,
        ],
        ["Long description", revision.longDescription, draft.longDescription],
        [
          "Highlights",
          revision.highlights.join("\n"),
          draft.highlights.join("\n"),
        ],
      ]
    : [];
  return (
    <details
      className="mt-4 rounded-md border p-3 text-sm"
      onToggle={(event) => {
        if (event.currentTarget.open && !revisions && !loading) void load();
      }}
    >
      <summary className="cursor-pointer font-semibold">Edit history</summary>
      <div className="mt-3 grid gap-3">
        <Button
          variant="outline"
          size="sm"
          disabled={busy}
          onClick={() => onCopy()}
        >
          Create editable copy
        </Button>
        {loading && <p role="status">Loading revisions…</p>}
        {error && (
          <div role="alert">
            {error}
            <Button variant="ghost" size="sm" onClick={load}>
              Retry
            </Button>
          </div>
        )}
        {revisions && (
          <label className="grid gap-2">
            Saved revision
            <NativeSelect
              aria-label="Saved revision"
              value={selected ?? ""}
              onChange={(event) => setSelected(Number(event.target.value))}
            >
              {revisions.map((row) => (
                <option key={row.version} value={row.version}>
                  Revision {row.version} · {row.origin} ·{" "}
                  {new Date(row.savedAt).toLocaleString()}
                  {row.authorId ? ` · ${row.authorId}` : ""}
                </option>
              ))}
            </NativeSelect>
          </label>
        )}
        {revision && (
          <>
            <p className="text-xs text-muted-foreground">
              Changes from this saved revision to the displayed draft. Restoring
              creates an editable copy with its original evidence.
            </p>
            {fields.map(([label, before, after]) => (
              <section key={label}>
                <h4 className="text-xs font-semibold">{label}</h4>
                <p className="whitespace-pre-wrap break-words text-xs leading-6">
                  {diffText(before, after).map((part, index) =>
                    part.kind === "added" ? (
                      <ins
                        className="bg-emerald-100 text-emerald-950"
                        key={index}
                      >
                        {part.text}
                      </ins>
                    ) : part.kind === "removed" ? (
                      <del className="bg-red-100 text-red-950" key={index}>
                        {part.text}
                      </del>
                    ) : (
                      <span key={index}>{part.text}</span>
                    ),
                  )}
                </p>
              </section>
            ))}
            <Button
              variant="outline"
              size="sm"
              disabled={busy}
              onClick={() => onCopy(revision.version)}
            >
              Restore as editable copy
            </Button>
          </>
        )}
      </div>
    </details>
  );
}
