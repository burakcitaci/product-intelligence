import { useEffect, useState } from "react";
import { Sparkles, Upload } from "lucide-react";
import { request } from "@/lib/api";
import type { KnowledgeDocument } from "@/lib/contracts";
import { GenerationPresets } from "@/components/generation-presets";
import {
  GenerationSettings,
  type RetrievalMode,
} from "@/components/generation-settings";
import {
  KnowledgeDocuments,
  documentIsReady,
} from "@/components/knowledge-documents";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogHeader,
  DialogTitle,
  DialogDescription,
  DialogFooter,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NativeSelect } from "@/components/ui/native-select";

type Readiness = {
  defaultModel: string;
  models: { name: string; available: boolean }[];
  generationAvailable: boolean;
  retrievalAvailable: boolean;
  embeddingAvailable: boolean;
  vectorAvailable: boolean;
};
type Settings = {
  model: string;
  retrievalMode: RetrievalMode;
  includeFacts: boolean;
  topK: number;
};

type Props = {
  open: boolean;
  userId: string;
  language: string;
  busy: boolean;
  error: string;
  settings: Settings;
  onSettingsChange: (settings: Settings) => void;
  onClose: () => void;
  onGenerate: () => void;
  documents: KnowledgeDocument[];
  file: File | null;
  onFileChange: (file: File | null) => void;
  onDocumentUpdated: (
    document: import("@/components/knowledge-documents").KnowledgeDocumentView,
  ) => void;
  onUpload: () => void;
  onRemove: (
    document: import("@/components/knowledge-documents").KnowledgeDocumentView,
  ) => void;
  onSupersede: (id: string, replacement: string) => void;
};

export function GenerationDialog(props: Props) {
  const {
    open,
    userId,
    language,
    busy,
    error,
    settings,
    onSettingsChange,
    documents,
  } = props;
  const [readiness, setReadiness] = useState<Readiness>();
  const [readinessError, setReadinessError] = useState("");
  const [refresh, setRefresh] = useState(0);
  const [checking, setChecking] = useState(false);
  useEffect(() => {
    if (!open) return;
    const controller = new AbortController();
    setChecking(true);
    setReadinessError("");
    setReadiness(undefined);
    request<Readiness>("/api/generation/readiness", {
      signal: controller.signal,
    })
      .then(setReadiness)
      .catch((error) => {
        if (!controller.signal.aborted) setReadinessError(error.message);
      })
      .finally(() => {
        if (!controller.signal.aborted) setChecking(false);
      });
    return () => controller.abort();
  }, [open, refresh]);
  useEffect(() => {
    if (
      readiness &&
      !readiness.models.some((model) => model.name === settings.model)
    )
      onSettingsChange({ ...settings, model: readiness.defaultModel });
  }, [readiness, settings.model]);
  const usingDocuments = settings.retrievalMode !== "None";
  const available = readiness?.models.find(
    (model) => model.name === settings.model,
  )?.available;
  const canGenerate =
    available &&
    (!usingDocuments ||
      (readiness?.retrievalAvailable && documents.some(documentIsReady)));
  return (
    <Dialog
      open={open}
      onOpenChange={(value) => {
        if (!value && !busy) props.onClose();
      }}
    >
      <DialogContent className="max-h-[calc(100dvh-2rem)] max-w-2xl overflow-y-auto">
        <div className="grid gap-5">
          <DialogHeader>
            <DialogTitle>
              New {language === "de" ? "German" : "English"} draft
            </DialogTitle>
            <DialogDescription>
              Choose the verified information used to prepare this draft.
            </DialogDescription>
          </DialogHeader>
          <div className="rounded-md border p-3 text-xs" role="status">
            {checking
              ? "Checking generation services…"
              : readinessError || !readiness?.generationAvailable
                ? "Generation service is unavailable. Start Ollama and refresh."
                : !available
                  ? "The selected model is not installed in Ollama."
                  : "Generation model ready."}
            {readiness && (
              <p className="mt-1 text-muted-foreground">
                Document retrieval · Embeddings{" "}
                {readiness.embeddingAvailable ? "ready" : "unavailable"} ·
                Search {readiness.vectorAvailable ? "ready" : "unavailable"}
              </p>
            )}
            <Button
              type="button"
              size="sm"
              variant="ghost"
              disabled={checking}
              onClick={() => setRefresh((value) => value + 1)}
            >
              Refresh readiness
            </Button>
          </div>
          <Label className="grid gap-2">
            Model
            <NativeSelect
              className="w-full"
              disabled={busy || checking}
              value={settings.model}
              onChange={(event) =>
                onSettingsChange({ ...settings, model: event.target.value })
              }
            >
              {!readiness && <option value="">Checking models…</option>}
              {readiness?.models.map((model) => (
                <option key={model.name} value={model.name}>
                  {model.name}
                  {model.available ? "" : " · Not installed"}
                </option>
              ))}
            </NativeSelect>
          </Label>
          <GenerationPresets
            userId={userId}
            settings={settings}
            onApply={onSettingsChange}
          />
          <GenerationSettings
            {...settings}
            hasKnowledge={documents.some(documentIsReady)}
            disabled={busy}
            onIncludeFactsChange={(includeFacts) =>
              onSettingsChange({ ...settings, includeFacts })
            }
            onRetrievalModeChange={(retrievalMode) =>
              onSettingsChange({ ...settings, retrievalMode })
            }
            onTopKChange={(topK) => onSettingsChange({ ...settings, topK })}
          />
          <div className="grid gap-3 rounded-md border p-4">
            <strong>Product knowledge · {documents.length} documents</strong>
            <KnowledgeDocuments
              onUpdated={props.onDocumentUpdated}
              documents={documents}
              busy={busy}
              onRemove={props.onRemove}
              onSupersede={props.onSupersede}
            />
            <Label className="grid gap-2">
              Upload instructions
              <Input
                type="file"
                accept=".txt,.md,.pdf,.csv,.json,.xml"
                onChange={(event) =>
                  props.onFileChange(event.target.files?.[0] ?? null)
                }
              />
            </Label>
            <Button
              type="button"
              variant="outline"
              disabled={busy || !props.file}
              onClick={props.onUpload}
            >
              <Upload />
              Upload and index
            </Button>
          </div>
          {error && (
            <Alert className="border-destructive/40 text-destructive">
              <AlertDescription>{error}</AlertDescription>
            </Alert>
          )}
          <DialogFooter>
            <Button
              type="button"
              variant="outline"
              disabled={busy}
              onClick={props.onClose}
            >
              Cancel
            </Button>
            <Button
              type="button"
              disabled={busy || !canGenerate}
              onClick={props.onGenerate}
            >
              <Sparkles />
              Generate draft
            </Button>
          </DialogFooter>
        </div>
      </DialogContent>
    </Dialog>
  );
}
