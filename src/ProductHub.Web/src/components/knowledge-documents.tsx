import { SourceImpact } from "@/components/source-impact";
import { request } from "@/lib/api";
import { useState } from "react";
import { Trash2 } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";

export type KnowledgeDocumentView = {
  id: string;
  fileName: string;
  status: number | string;
  createdAt?: string;
  revision?: string | null;
  extractionVersion?: string;
  productId?: string;
  processingStage?: string;
  errorCode?: string | null;
  supersededByDocumentId?: string | null;
};
export const documentIsReady = (document: KnowledgeDocumentView) =>
  !document.supersededByDocumentId &&
  (document.status === 1 ||
    String(document.status).toLowerCase() === "completed");
export function KnowledgeDocuments({
  documents,
  busy,
  onRemove,
  onSupersede,
  onUpdated,
}: {
  onUpdated?: (document: KnowledgeDocumentView) => void;
  documents: KnowledgeDocumentView[];
  busy: boolean;
  onRemove: (document: KnowledgeDocumentView) => void;
  onSupersede: (id: string, replacementId: string) => void;
}) {
  const [retryError, setRetryError] = useState("");
  const [retrying, setRetrying] = useState("");
  const [replacements, setReplacements] = useState<Record<string, string>>({});
  return (
    <div className="grid gap-2">
      {retryError && (
        <p role="alert" className="text-xs text-destructive">
          {retryError}
        </p>
      )}
      <p className="text-xs text-muted-foreground">
        Upload a new revision, then supersede the old source. Saved draft
        evidence remains available.
      </p>
      {documents.map((document) => {
        const failed = document.status === 2 || String(document.status).toLowerCase() === "failed";
        const ready = documentIsReady(document);
        const newer = documents.filter(
          (candidate) =>
            candidate.id !== document.id &&
            documentIsReady(candidate) &&
            new Date(candidate.createdAt ?? 0) >
              new Date(document.createdAt ?? 0),
        );
        return (
          <div key={document.id} className="rounded-md border p-3">
            <div className="flex flex-wrap items-center gap-2">
              <span className="min-w-28 flex-1 wrap-anywhere text-sm font-medium">
                {document.fileName}
              </span>
              <Badge tone={document.supersededByDocumentId ? "stale" : ready ? "success" : failed ? "critical" : "info"}>
                {document.supersededByDocumentId
                  ? "Superseded"
                  : ready
                    ? "Ready"
                    : failed
                      ? "Failed"
                      : (document.processingStage ?? "Indexing")}
              </Badge>
              <Button
                type="button"
                size="icon"
                variant="ghost"
                disabled={busy}
                aria-label={`Remove ${document.fileName}`}
                title="Remove source"
                onClick={() => onRemove(document)}
              >
                <Trash2 />
              </Button>
            </div>
            {document.errorCode && (
              <p className="mt-1 text-xs text-destructive">
                {document.errorCode === "empty-document"
                  ? "This file contains no extractable text. Upload a text-based PDF or paste its contents into a text file."
                  : `Processing failed · ${document.errorCode}`}
              </p>
            )}
            {document.productId && failed && (
                <Button
                  type="button"
                  size="sm"
                  variant="outline"
                  disabled={busy || Boolean(retrying)}
                  onClick={async () => {
                    setRetrying(document.id);
                    setRetryError("");
                    try {
                      const updated = await request<KnowledgeDocumentView>(
                        `/api/products/${document.productId}/documents/${document.id}/retry`,
                        { method: "POST" },
                      );
                      onUpdated?.(updated);
                    } catch (error) {
                      setRetryError((error as Error).message);
                    } finally {
                      setRetrying("");
                    }
                  }}
                >
                  Retry processing
                </Button>
              )}
            {document.productId && (
              <SourceImpact
                key={`${document.id}:${document.supersededByDocumentId}`}
                productId={document.productId}
                documentId={document.id}
              />
            )}
            <details className="text-xs text-muted-foreground">
              <summary className="cursor-pointer">Revision details</summary>
              <p className="mt-1 break-all">
                {document.revision ?? "Legacy revision"}
                <br />
                {document.extractionVersion ?? "legacy"}
                {document.supersededByDocumentId && (
                  <>
                    <br />
                    Superseded by {document.supersededByDocumentId}
                  </>
                )}
              </p>
            </details>
            {documentIsReady(document) && newer.length > 0 && (
              <div className="mt-2 flex flex-wrap gap-2">
                <NativeSelect
                  aria-label={`Replacement for ${document.fileName}`}
                  disabled={busy}
                  value={replacements[document.id] ?? ""}
                  onChange={(event) =>
                    setReplacements((values) => ({
                      ...values,
                      [document.id]: event.target.value,
                    }))
                  }
                >
                  <option value="">Supersede with…</option>
                  {newer.map((candidate) => (
                    <option value={candidate.id} key={candidate.id}>
                      {candidate.fileName} · {candidate.id.slice(0, 8)}
                    </option>
                  ))}
                </NativeSelect>
                <Button
                  type="button"
                  size="sm"
                  variant="outline"
                  disabled={busy || !replacements[document.id]}
                  onClick={() =>
                    onSupersede(document.id, replacements[document.id])
                  }
                >
                  Supersede source
                </Button>
              </div>
            )}
          </div>
        );
      })}
    </div>
  );
}
