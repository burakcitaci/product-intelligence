import { useEffect, useState } from "react";
import { RefreshCw } from "lucide-react";
import { Badge, type StatusTone } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";
import { Table, TableBody, TableCell, TableHead, TableHeader, TablePagination, TableRow } from "@/components/ui/table";

type Source = {
  citation: string;
  score: number;
  graphPath?: string[] | null;
  documentRevision?: string | null;
  chunkRevision?: string | null;
  retrievalVersion?: string | null;
  denseCandidateCount?: number;
  lexicalCandidateCount?: number;
  graphCacheHit?: boolean | null;
  graphRevision?: string | null;
  graphHops?: number | null;
  graphConcepts?: string[] | null;
};
type Attempt = {
  id: string;
  generationId?: string | null;
  jobId?: string | null;
  draftId?: string | null;
  language: string;
  model?: string | null;
  retrievalMode: string;
  includeFacts?: boolean | null;
  requestedTopK?: number | null;
  status: string;
  stage: string;
  startedAt: string;
  completedAt?: string | null;
  durationMs?: number | null;
  errorCode?: string | null;
  errorMessage?: string | null;
  metadata?: {
    provider: string;
    promptVersion: string;
    correlationId: string;
    inputTokens?: number | null;
    outputTokens?: number | null;
    retrievalStatus: string;
    retrievalDurationMs?: number | null;
    retrievedChunkCount: number;
    retrievedDocumentCount: number;
    retrievalSources: Source[];
    parameters?: { temperature: number; seed?: number | null; maxOutputTokens: number; schemaVersion: string } | null;
  } | null;
};
type AuditPage = { items: Attempt[]; page: number; totalCount: number; totalPages: number };
type AuditSnapshot = { query: string; data: AuditPage; loadedAt: Date };

const columns = ["Started", "Attempt", "Language", "Model", "RAG", "Facts", "Status", "Duration", "Tokens", "Result / error", "Draft"];
const statuses = [
  ["all", "All statuses"],
  ["failed", "Failed"],
  ["succeeded", "Succeeded"],
  ["cancelled", "Cancelled"],
  ["inprogress", "In progress"],
  ["queued", "Queued"],
];
const tones: Partial<Record<string, StatusTone>> = {
  Failed: "critical",
  Succeeded: "success",
  Cancelled: "unavailable",
  InProgress: "info",
  Queued: "info",
};
const dateTime = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

function AttemptDetails({ item }: { item: Attempt }) {
  const { metadata } = item;
  const fields = [
    ["Attempt", item.id],
    ["Generation", item.generationId ?? "Not started"],
    ["Job", item.jobId ?? "Synchronous request"],
    ["Provider", metadata?.provider ?? "Not recorded"],
    ["Prompt", metadata?.promptVersion ?? "Not recorded"],
    ["Trace", metadata?.correlationId ?? "Not recorded"],
    ["Completed", item.completedAt ? dateTime.format(new Date(item.completedAt)) : "Unavailable"],
    ["Top-K", item.requestedTopK ?? "Not requested"],
  ];
  return (
    <details className="mt-2">
      <summary className="table-row-action">Attempt details</summary>
      <dl className="mt-2 grid gap-1 break-all text-muted-foreground">
        {fields.map(([label, value]) => (
          <div key={label}>
            <dt className="inline font-medium">{label} </dt>
            <dd className="inline">{value}</dd>
          </div>
        ))}
      </dl>
      {metadata?.parameters && (
        <p>Temperature {metadata.parameters.temperature} · Seed {metadata.parameters.seed ?? "unset"} · Max tokens {metadata.parameters.maxOutputTokens} · {metadata.parameters.schemaVersion}</p>
      )}
      {metadata && (
        <p>Retrieval {metadata.retrievalStatus} · {metadata.retrievalDurationMs == null ? "Duration unavailable" : `${metadata.retrievalDurationMs} ms`} · {metadata.retrievedChunkCount} chunks / {metadata.retrievedDocumentCount} documents</p>
      )}
      {metadata?.retrievalSources.map((source, index) => (
        <div key={index} className="mt-2 rounded border p-2 wrap-anywhere">
          <strong>{source.citation} · {source.score.toFixed(3)}</strong>
          <p>{source.retrievalVersion} · {source.denseCandidateCount ?? "Unknown"} dense / {source.lexicalCandidateCount ?? "Unknown"} lexical candidates</p>
          {source.graphPath && <p>{source.graphPath.join(" → ")}</p>}
          {source.graphRevision && (
            <p className="wrap-anywhere">
              Graph {source.graphRevision}<br />
              Cache {source.graphCacheHit == null ? "Unknown" : source.graphCacheHit ? "Hit" : "Miss"} · Hops {source.graphHops ?? "Unknown"}<br />
              Concepts {source.graphConcepts?.join(", ")}
            </p>
          )}
          <p className="text-muted-foreground">Document {source.documentRevision ?? "legacy"} · Chunk {source.chunkRevision ?? "legacy"}</p>
        </div>
      ))}
    </details>
  );
}

export function GenerationAudit({
  api, productId, refreshKey, selectedDraftId, onViewDraft,
}: {
  api: string;
  productId: string;
  refreshKey: string;
  selectedDraftId?: string;
  onViewDraft: (id: string, language: string) => void;
}) {
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState("all");
  const [language, setLanguage] = useState("all");
  const [snapshot, setSnapshot] = useState<AuditSnapshot>();
  const [failure, setFailure] = useState<{ query: string; message: string }>();
  const [loading, setLoading] = useState(true);
  const [refresh, setRefresh] = useState(0);
  const query = new URLSearchParams({ page: String(page), pageSize: "25", status, language }).toString();
  const current = snapshot?.query === query ? snapshot : undefined;
  const data = current?.data;
  const error = failure?.query === query ? failure.message : undefined;

  useEffect(() => {
    const abort = new AbortController();
    let timer: ReturnType<typeof setTimeout> | undefined;
    setLoading(true);

    async function load() {
      try {
        const response = await fetch(`${api}/api/products/${productId}/generations?${query}`, {
          credentials: "include",
          signal: abort.signal,
        });
        if (!response.ok) throw new Error("Could not load model audit. Refresh to retry.");
        const next: AuditPage = await response.json();
        if (abort.signal.aborted) return;
        const resolvedQuery = new URLSearchParams(query);
        resolvedQuery.set("page", String(next.page));
        setSnapshot({ query: resolvedQuery.toString(), data: next, loadedAt: new Date() });
        setFailure(undefined);
        if (next.page !== page) setPage(next.page);
        if (next.items.some((item) => item.status === "Queued" || item.status === "InProgress")) {
          timer = setTimeout(load, 2000);
        }
      } catch (error) {
        if (!abort.signal.aborted) setFailure({ query, message: (error as Error).message });
      } finally {
        if (!abort.signal.aborted) setLoading(false);
      }
    }

    void load();
    return () => { abort.abort(); clearTimeout(timer); };
  }, [api, productId, page, query, refreshKey, refresh]);

  return (
    <section aria-label="Generation attempt audit" className="table-stack">
      <h3 className="table-section-title">All generation attempts</h3>
      <div className="table-toolbar">
        <div className="table-filter-group">
          <label className="grid gap-1 text-xs">
            Audit status
            <NativeSelect aria-label="Audit status" value={status} onChange={(event) => { setStatus(event.target.value); setPage(1); }}>
              {statuses.map(([value, label]) => <option value={value} key={value}>{label}</option>)}
            </NativeSelect>
          </label>
          <label className="grid gap-1 text-xs">
            Audit language
            <NativeSelect aria-label="Audit language" value={language} onChange={(event) => { setLanguage(event.target.value); setPage(1); }}>
              <option value="all">All languages</option>
              <option value="de">Deutsch</option>
              <option value="en">English</option>
            </NativeSelect>
          </label>
        </div>
        <Button size="sm" variant="outline" aria-disabled={loading}
          onClick={() => { if (!loading) setRefresh((value) => value + 1); }}>
          <RefreshCw />Refresh audit
        </Button>
      </div>
      {error && (
        <p role="alert" data-tone={current ? "stale" : "critical"} className="rounded-md border p-3 text-sm">
          {error}
          {current && <> Showing results last loaded {dateTime.format(current.loadedAt)}.</>}
        </p>
      )}
      <Table label="Generation attempts" density="compact" aria-busy={loading}>
        <TableHeader>
          <TableRow>
            {columns.map((label) => (
              <TableHead key={label} data-align={label === "Duration" || label === "Tokens" ? "numeric" : undefined}>{label}</TableHead>
            ))}
          </TableRow>
        </TableHeader>
        <TableBody>
          {!data?.items.length ? (
            <TableRow>
              <TableCell colSpan={columns.length} className="table-empty">
                {loading ? "Loading generation attempts…" : error ? "Generation attempts unavailable." : "No generation attempts match these filters."}
              </TableCell>
            </TableRow>
          ) : data.items.map((item) => (
            <TableRow key={item.id}>
              <TableCell className="whitespace-nowrap tabular-nums">{dateTime.format(new Date(item.startedAt))}</TableCell>
              <TableCell><code>{item.id.slice(0, 8)}</code></TableCell>
              <TableCell>{item.language.toUpperCase()}</TableCell>
              <TableCell className="max-w-48 wrap-anywhere">{item.model ?? "Unavailable"}</TableCell>
              <TableCell>{item.retrievalMode}</TableCell>
              <TableCell>{item.includeFacts == null ? "Unknown" : item.includeFacts ? "Included" : "Excluded"}</TableCell>
              <TableCell>
                <Badge tone={tones[item.status] ?? "unknown"}>{item.status === "InProgress" ? "In progress" : item.status}</Badge>
                {item.stage && item.stage !== item.status && <p className="mt-1 text-muted-foreground">{item.stage}</p>}
              </TableCell>
              <TableCell data-align="numeric">
                {item.durationMs == null ? "Unavailable" : `${(item.durationMs / 1000).toFixed(1)} s`}
              </TableCell>
              <TableCell data-align="numeric" className="whitespace-nowrap">
                {item.metadata?.inputTokens == null && item.metadata?.outputTokens == null
                  ? "Unavailable"
                  : `${item.metadata?.inputTokens ?? "Unknown"} in / ${item.metadata?.outputTokens ?? "Unknown"} out`}
              </TableCell>
              <TableCell className="min-w-56 max-w-md wrap-anywhere">
                <p className={item.status === "Failed" ? "font-medium text-destructive" : undefined}>
                  {item.errorMessage ?? (item.status === "Succeeded" ? "Draft saved" : item.status === "Cancelled" ? "Request cancelled" : "No saved draft yet")}
                </p>
                {item.errorCode && <code className="mt-1 block">{item.errorCode}</code>}
                <AttemptDetails item={item} />
              </TableCell>
              <TableCell>
                {item.draftId ? (
                  <Button size="sm" variant="ghost" disabled={item.draftId === selectedDraftId}
                    onClick={() => item.draftId && onViewDraft(item.draftId, item.language)}>
                    {item.draftId === selectedDraftId ? "Viewing" : "View draft"}
                  </Button>
                ) : <span className="text-muted-foreground">No draft</span>}
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
      {(data || loading || (snapshot && !error)) && (
        <TablePagination label="Generation attempt pages"
          summary={data ? `${data.totalCount} ${data.totalCount === 1 ? "attempt" : "attempts"}` : "Loading attempts…"}
          page={data?.page ?? page} totalPages={data?.totalPages ?? snapshot?.data.totalPages ?? page}
          busy={loading || !data} onPageChange={setPage} />
      )}
    </section>
  );
}
