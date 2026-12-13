import type { RetrievalMode } from "@/components/generation-settings";
import type { KnowledgeDocumentView } from "@/components/knowledge-documents";

export type Attribute = { name: string; value: string; unit?: string };
export type Catalog = {
  id: string;
  name: string;
  description: string;
  productCount: number;
};
export type Product = {
  id: string;
  sku: string;
  name: string;
  brand: string;
  catalogId?: string;
  categoryId?: string;
  attributes: Attribute[];
  updatedAt: string;
  rowVersion: string;
};
export type Draft = {
  review?: import("@/components/evidence-review").ClaimReviewReport | null;
  id: string;
  productId: string;
  language: string;
  title: string;
  shortDescription: string;
  longDescription: string;
  highlights: string[];
  status: number | string;
  isCurrent: boolean;
  createdAt: string;
  generationId: string;
  version: number;
  sourceDraftId?: string | null;
};
export type Generation = {
  id: string;
  provider: string;
  model: string;
  promptVersion: string;
  durationMs?: number;
  inputTokens?: number;
  outputTokens?: number;
  correlationId: string;
  startedAt: string;
  completedAt?: string;
  status: string;
  errorCode?: string;
  groundingMode: string;
  retrievalMode?: RetrievalMode;
  includeFacts?: boolean;
  requestedTopK?: number;
  retrievalStatus: string;
  retrievalDurationMs?: number;
  retrievedChunkCount: number;
  retrievedDocumentCount: number;
  retrievalSources: {
    documentId: string;
    fileName: string;
    citation: string;
    score: number;
    graphHops?: number | null;
    graphPath?: string[] | null;
    documentRevision?: string | null;
    chunkRevision?: string | null;
    retrievalVersion?: string | null;
    denseCandidateCount?: number;
    lexicalCandidateCount?: number;
    graphRevision?: string | null;
    graphCacheHit?: boolean | null;
    graphConcepts?: string[] | null;
  }[];
  retrievalErrorCode?: string;
};
export type KnowledgeDocument = KnowledgeDocumentView & {
  id: string;
  productId: string;
  fileName: string;
  status: number | string;
  chunkCount: number;
};
export type DraftHistoryRow = {
  draft: Draft;
  version: string;
  title: string;
  createdAt: string;
  status: string;
};
export type DraftForm = {
  title: string;
  shortDescription: string;
  longDescription: string;
  highlights: string;
};
export type CurrentUser = {
  id: string;
  email: string;
  displayName: string;
  role: "Admin" | "User";
};
export type StorefrontProduct = Product & {
  approvedContent?: {
    title: string;
    shortDescription: string;
    longDescription: string;
    highlights: string[];
    language: string;
  };
};
