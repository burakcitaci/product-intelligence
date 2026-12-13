import { useEffect, useRef, useState } from "react";
import { request } from "@/lib/api";
import type { Draft, Generation } from "@/lib/contracts";
import { DraftComparison } from "@/components/draft-comparison";
import type { RetrievalMode } from "@/components/generation-settings";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";

type Variant = { model: string; retrievalMode: RetrievalMode };
type Attempt = {
  experimentId: string;
  jobId: string;
  status: string;
  stage: string;
  draftId?: string;
  errorMessage?: string;
  model: string;
  retrievalMode: string;
  language: string;
  createdAt: string;
  metadata?: Generation;
};
const modes: RetrievalMode[] = ["None", "Naive", "Advanced", "Graph"];
export function GenerationExperiments({
  productId,
  language,
  includeFacts,
  topK,
  onViewDraft,
}: {
  productId: string;
  language: string;
  includeFacts: boolean;
  topK: number;
  onViewDraft: (id: string, language: string) => void;
}) {
  const [models, setModels] = useState<string[]>([]);
  const [variants, setVariants] = useState<Variant[]>([]);
  const [attempts, setAttempts] = useState<Attempt[]>([]);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const [pair, setPair] = useState<Draft[]>();
  const pending = useRef<{ key: string; payload: string } | undefined>(
    undefined,
  );
  useEffect(() => {
    const controller = new AbortController();
    request<{
      defaultModel: string;
      models: { name: string; available: boolean }[];
    }>("/api/generation/readiness", { signal: controller.signal })
      .then((data) => {
        setModels(
          data.models
            .filter((model) => model.available)
            .map((model) => model.name),
        );
        setVariants([
          { model: data.defaultModel, retrievalMode: "None" },
          { model: data.defaultModel, retrievalMode: "Advanced" },
        ]);
      })
      .catch((error) => {
        if (!controller.signal.aborted) setError(error.message);
      });
    return () => controller.abort();
  }, [productId]);
  useEffect(() => {
    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout>;
    async function load() {
      try {
        const rows = await request<Attempt[]>(
          `/api/products/${productId}/experiments`,
          { signal: controller.signal },
        );
        if (controller.signal.aborted) return;
        setAttempts(rows);
        if (
          rows.some(
            (row) => row.status === "Queued" || row.status === "Running",
          )
        )
          timer = setTimeout(load, 1500);
      } catch (error) {
        if (!controller.signal.aborted) setError((error as Error).message);
      }
    }
    void load();
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [productId, refresh]);
  async function start() {
    const payload = JSON.stringify({ language, includeFacts, topK, variants });
    if (pending.current?.payload !== payload)
      pending.current = { key: crypto.randomUUID(), payload };
    setBusy(true);
    setError("");
    try {
      await request(`/api/products/${productId}/experiments`, {
        method: "POST",
        headers: { "Idempotency-Key": pending.current!.key },
        body: payload,
      });
      pending.current = undefined;
      setRefresh((value) => value + 1);
    } catch (error) {
      setError((error as Error).message);
    } finally {
      setBusy(false);
    }
  }
  const groups = [...new Set(attempts.map((row) => row.experimentId))];
  return (
    <div className="grid gap-4 py-3">
      <div>
        <h3 className="text-sm font-semibold">Compare models and retrieval</h3>
        <p className="mt-1 text-xs text-muted-foreground">
          Each comparison captures the same product facts and source revisions
          before queuing its variants. Results stay in the audit and draft
          history. Language {language.toUpperCase()} ·{" "}
          {includeFacts ? "With" : "Without"} facts · Up to {topK} excerpts.
        </p>
      </div>
      {variants.map((variant, index) => (
        <div className="flex flex-wrap gap-2" key={index}>
          <NativeSelect
            aria-label={`Variant ${index + 1} model`}
            value={variant.model}
            onChange={(event) =>
              setVariants((rows) =>
                rows.map((row, position) =>
                  position === index
                    ? { ...row, model: event.target.value }
                    : row,
                ),
              )
            }
          >
            {models.map((model) => (
              <option key={model}>{model}</option>
            ))}
          </NativeSelect>
          <NativeSelect
            aria-label={`Variant ${index + 1} retrieval`}
            value={variant.retrievalMode}
            onChange={(event) =>
              setVariants((rows) =>
                rows.map((row, position) =>
                  position === index
                    ? {
                        ...row,
                        retrievalMode: event.target.value as RetrievalMode,
                      }
                    : row,
                ),
              )
            }
          >
            {modes.map((mode) => (
              <option key={mode}>{mode}</option>
            ))}
          </NativeSelect>
          {variants.length > 2 && (
            <Button
              size="sm"
              variant="ghost"
              onClick={() =>
                setVariants((rows) =>
                  rows.filter((_, position) => position !== index),
                )
              }
            >
              Remove
            </Button>
          )}
        </div>
      ))}
      <div className="flex flex-wrap gap-2">
        <Button
          variant="outline"
          size="sm"
          disabled={variants.length >= 4 || !models.length || busy}
          onClick={() =>
            setVariants((rows) => [
              ...rows,
              { model: models[0], retrievalMode: "Graph" },
            ])
          }
        >
          Add variant
        </Button>
        <Button
          size="sm"
          disabled={
            busy ||
            variants.length < 2 ||
            variants.some((variant) => !models.includes(variant.model))
          }
          onClick={start}
        >
          {busy ? "Capturing inputs…" : "Run comparison"}
        </Button>
      </div>
      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}
      {groups.map((id) => (
        <section key={id} className="rounded-md border p-3">
          <h4 className="mb-2 text-xs font-semibold">
            Comparison {id.slice(0, 8)}
          </h4>
          <div className="grid gap-3">
            {attempts
              .filter((row) => row.experimentId === id)
              .map((row) => (
                <div
                  key={row.jobId}
                  className="flex flex-wrap items-center justify-between gap-2 text-xs"
                >
                  <div>
                    <strong>
                      {row.model} · {row.retrievalMode}
                    </strong>
                    <p>
                      {row.status} ·{" "}
                      {row.metadata?.durationMs == null
                        ? row.stage
                        : `${(row.metadata.durationMs / 1000).toFixed(1)}s`}{" "}
                      · {row.metadata?.inputTokens ?? "—"} in /{" "}
                      {row.metadata?.outputTokens ?? "—"} out ·{" "}
                      {row.metadata?.retrievedChunkCount ?? 0} excerpts
                    </p>
                    {row.errorMessage && (
                      <p className="text-destructive">{row.errorMessage}</p>
                    )}
                  </div>
                  {row.draftId && (
                    <Button
                      variant="ghost"
                      size="sm"
                      onClick={() => onViewDraft(row.draftId!, row.language)}
                    >
                      View draft
                    </Button>
                  )}
                </div>
              ))}
          </div>
          {attempts.filter((row) => row.experimentId === id && row.draftId)
            .length >= 2 && (
            <Button
              variant="outline"
              size="sm"
              className="mt-3"
              onClick={async () => {
                setError("");
                try {
                  const rows = attempts.filter(
                    (row) => row.experimentId === id && row.draftId,
                  );
                  setPair(
                    await Promise.all(
                      rows.map((row) =>
                        request<Draft>(`/api/drafts/${row.draftId}`),
                      ),
                    ),
                  );
                } catch (error) {
                  setError((error as Error).message);
                }
              }}
            >
              Compare saved results
            </Button>
          )}
        </section>
      ))}
      {pair && (
        <DraftComparison
          selected={pair[0]}
          drafts={pair}
          audits={Object.fromEntries(
            attempts
              .filter((row) => row.draftId && row.metadata)
              .map((row) => [row.draftId!, row.metadata!]),
          )}
        />
      )}
    </div>
  );
}
