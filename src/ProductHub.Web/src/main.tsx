import { SourceFactsDialog } from "@/components/source-facts-dialog";
import { GenerationExperiments } from "@/components/generation-experiments";
import { GenerationDialog } from "@/components/generation-dialog";
import { API, ApiError, request } from "@/lib/api";
import type {
  Attribute,
  Catalog,
  Product,
  Draft,
  Generation,
  KnowledgeDocument,
  DraftHistoryRow,
  DraftForm,
  CurrentUser,
  StorefrontProduct,
} from "@/lib/contracts";
import {
  ConfirmationProvider,
  useConfirmation,
} from "@/components/confirmation-provider";
import { useGenerationJobs, jobIsActive } from "@/hooks/use-generation-jobs";
import { type KnowledgeDocumentView } from "@/components/knowledge-documents";
import { GenerationAudit } from "@/components/generation-audit";
import { GenerationProgress } from "@/components/generation-progress";
import React, { useEffect, useMemo, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
import type { ColumnDef } from "@tanstack/react-table";
import {
  Check,
  CircleCheckBig,
  CircleX,
  Pencil,
  Pin,
  Sparkles,
  Trash2,
  Upload,
  X,
} from "lucide-react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { NativeSelect } from "@/components/ui/native-select";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Textarea } from "@/components/ui/textarea";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { type RetrievalMode } from "@/components/generation-settings";
import { DataTable } from "@/components/data-table";
import { AppShell } from "@/components/app-shell";
import { CatalogOverview } from "@/components/catalog-overview";
import { CatalogDetail } from "@/components/catalog-detail";
import { ProductSheet } from "@/components/product-sheet";
import { ProductDetail } from "@/components/product-detail";
import { draftStatusLabel, StatusBadge } from "@/components/status-badge";
import { ViewerDashboard } from "@/components/viewer-dashboard";
import { Toaster, toast } from "sonner";
import "./shadcn.css";
import "./auth.css";
import "./admin.css";
import "./workspace.css";

function App() {
  const confirm = useConfirmation();
  const [currentUser, setCurrentUser] = useState<
    CurrentUser | null | undefined
  >(undefined);
  const [catalogs, setCatalogs] = useState<Catalog[]>([]);
  const [catalogId, setCatalogId] = useState(
    () => new URLSearchParams(location.search).get("catalog") ?? "",
  );
  const [products, setProducts] = useState<Product[]>([]);
  const [selectedId, setSelectedId] = useState(
    () => new URLSearchParams(location.search).get("product") ?? "",
  );
  const [drafts, setDrafts] = useState<Draft[]>([]);
  const [draftId, setDraftId] = useState(
    () => new URLSearchParams(location.search).get("draft") ?? "",
  );
  const [draftPage, setDraftPage] = useState(1);
  const [draftPages, setDraftPages] = useState(0);
  const [draftTab, setDraftTab] = useState("history");
  const [generations, setGenerations] = useState<Record<string, Generation>>(
    {},
  );
  const [language, setLanguage] = useState<"de" | "en">(() =>
    new URLSearchParams(location.search).get("language") === "en" ? "en" : "de",
  );
  const [busy, setBusy] = useState(false);

  const [loadingCatalogs, setLoadingCatalogs] = useState(false);
  const [loadingProducts, setLoadingProducts] = useState(false);
  const [loadingDrafts, setLoadingDrafts] = useState(false);
  const [error, setError] = useState("");
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({});
  const reportError = (error: unknown) => {
    setError(
      [
        (error as Error).message,
        ...(error instanceof ApiError
          ? Object.values(error.fields).flat()
          : []),
      ].join(" "),
    );
    setFieldErrors(error instanceof ApiError ? error.fields : {});
  };
  const [dialog, setDialog] = useState<
    "catalog" | "product" | "facts" | "generate" | null
  >(null);
  const [retrievalMode, setRetrievalMode] = useState<RetrievalMode>("None");
  const [includeFacts, setIncludeFacts] = useState(true);
  const [topK, setTopK] = useState(5);
  const [model, setModel] = useState("");
  const [knowledgeDocuments, setKnowledgeDocuments] = useState<
    KnowledgeDocument[]
  >([]);
  const [knowledgeFile, setKnowledgeFile] = useState<File | null>(null);
  const [editingDraft, setEditingDraft] = useState(false);
  const [editVersion, setEditVersion] = useState<number>();
  const [draftForm, setDraftForm] = useState<DraftForm>({
    title: "",
    shortDescription: "",
    longDescription: "",
    highlights: "",
  });
  const [catalogForm, setCatalogForm] = useState({ name: "", description: "" });
  const [productForm, setProductForm] = useState({
    sku: "",
    name: "",
    brand: "",
    attributes: [] as Attribute[],
  });
  const [addAnotherProduct, setAddAnotherProduct] = useState(false);
  const [sourceFactsForm, setSourceFactsForm] = useState({
    name: "",
    brand: "",
    attributes: [] as Attribute[],
  });
  const activeCatalog = catalogs.find((x) => x.id === catalogId);
  const selected = products.find((p) => p.id === selectedId);
  const languageDrafts = useMemo(
    () =>
      drafts.filter(
        (d) =>
          d.productId === selectedId && d.language.toLowerCase() === language,
      ),
    [drafts, language, selectedId],
  );
  const draft =
    languageDrafts.find((d) => d.id === draftId) ?? languageDrafts[0];
  const dirty = Boolean(
    editingDraft &&
    draft &&
    (draftForm.title !== draft.title ||
      draftForm.shortDescription !== draft.shortDescription ||
      draftForm.longDescription !== draft.longDescription ||
      draftForm.highlights !== draft.highlights.join("\n")),
  );
  const canLeaveDraft = async () =>
    !dirty ||
    (await confirm({
      title: "Discard unsaved changes?",
      description:
        "Your edits to this draft have not been saved. Discard them to continue, or keep editing.",
      actionLabel: "Discard changes",
      cancelLabel: "Keep editing",
      destructive: true,
    }));
  const pushNavigation = useRef(false);
  const navigate = async (action: () => void) => {
    if (await canLeaveDraft()) {
      pushNavigation.current = true;
      setEditingDraft(false);
      action();
    }
  };
  useEffect(() => {
    if (!dirty) return;
    const protect = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = "";
    };
    window.addEventListener("beforeunload", protect);
    return () => window.removeEventListener("beforeunload", protect);
  }, [dirty]);
  const historyIndex = useRef(0);
  const ignorePop = useRef(false);
  const restoringUrl = useRef(false);
  useEffect(() => {
    historyIndex.current = history.state?.productHubIndex ?? 0;
    history.replaceState(
      { ...history.state, productHubIndex: historyIndex.current },
      "",
    );
  }, []);
  useEffect(() => {
    const url = new URL(location.href);
    for (const [key, value] of [
      ["catalog", catalogId],
      ["product", selectedId],
      ["language", language],
      ["draft", draftId],
    ]) {
      if (value) url.searchParams.set(key, value);
      else url.searchParams.delete(key);
    }
    if (restoringUrl.current) {
      restoringUrl.current = false;
      return;
    }
    if (url.href !== location.href) {
      if (pushNavigation.current) {
        historyIndex.current++;
        history.pushState({ productHubIndex: historyIndex.current }, "", url);
      } else
        history.replaceState(
          { productHubIndex: historyIndex.current },
          "",
          url,
        );
      pushNavigation.current = false;
    }
  }, [catalogId, selectedId, language, draftId]);
  useEffect(() => {
    const restore = async (event: PopStateEvent) => {
      if (ignorePop.current) {
        ignorePop.current = false;
        return;
      }
      const target = event.state?.productHubIndex ?? 0;
      if (!(await canLeaveDraft())) {
        ignorePop.current = true;
        history.go(historyIndex.current - target);
        return;
      }
      historyIndex.current = target;
      restoringUrl.current = true;
      const query = new URLSearchParams(location.search);
      setEditingDraft(false);
      setCatalogId(query.get("catalog") ?? "");
      setSelectedId(query.get("product") ?? "");
      setLanguage(query.get("language") === "en" ? "en" : "de");
      setDraftId(query.get("draft") ?? "");
    };
    window.addEventListener("popstate", restore);
    return () => window.removeEventListener("popstate", restore);
  }, [dirty]);
  useEffect(() => {
    if (
      currentUser?.role !== "Admin" ||
      !selectedId ||
      !catalogId ||
      products.some((product) => product.id === selectedId)
    )
      return;
    let disposed = false;
    request<Product>(`/api/products/${encodeURIComponent(selectedId)}`)
      .then((product) => {
        if (disposed) return;
        if (product.catalogId !== catalogId) {
          setSelectedId("");
          setError("This product is not in the selected catalog.");
          return;
        }
        setProducts((items) => [
          product,
          ...items.filter((item) => item.id !== product.id),
        ]);
      })
      .catch((error) => {
        if (!disposed) {
          setSelectedId("");
          setError((error as Error).message);
        }
      });
    return () => {
      disposed = true;
    };
  }, [selectedId, catalogId, currentUser?.role, products]);
  const loadCatalogs = async () => {
    setLoadingCatalogs(true);
    try {
      const data = await request<Catalog[]>("/api/catalogs");
      setCatalogs(data);
      setCatalogId((id) =>
        id && data.some((catalog) => catalog.id === id) ? id : "",
      );
    } finally {
      setLoadingCatalogs(false);
    }
  };
  const loadProducts = async (forCatalog = catalogId) => {
    setLoadingProducts(true);
    try {
      const data = await request<{ items: Product[] }>(
        `/api/products?page=1&pageSize=100${forCatalog ? `&catalogId=${forCatalog}` : ""}`,
      );
      setProducts(data.items);
    } finally {
      setLoadingProducts(false);
    }
  };
  const draftRequest = useRef(0);
  const loadDrafts = async (productId: string, page = draftPage) => {
    const requestedDraftId = new URLSearchParams(location.search).get("draft");
    const requestId = ++draftRequest.current;
    setLoadingDrafts(true);
    try {
      const data = await request<{
        items: Draft[];
        generations: Record<string, Generation>;
        page: number;
        totalPages: number;
      }>(
        `/api/products/${productId}/draft-workspace?page=${page}&pageSize=25${requestedDraftId ? `&draftId=${encodeURIComponent(requestedDraftId)}` : ""}`,
      );
      if (requestId !== draftRequest.current) return;
      setDrafts(data.items);
      setGenerations(data.generations);
      setDraftPage(data.page);
      setDraftPages(data.totalPages);
      setDraftId((id) =>
        data.items.some((item) => item.id === (requestedDraftId || id))
          ? requestedDraftId || id
          : (data.items[0]?.id ?? ""),
      );
    } finally {
      if (requestId === draftRequest.current) setLoadingDrafts(false);
    }
  };
  useEffect(() => {
    request<CurrentUser>("/api/auth/me")
      .then(setCurrentUser)
      .catch(() => setCurrentUser(null));
  }, []);
  useEffect(() => {
    if (currentUser?.role === "Admin")
      loadCatalogs().catch((e) => setError(e.message));
  }, [currentUser?.role]);
  useEffect(() => {
    if (currentUser?.role === "Admin" && catalogId)
      loadProducts(catalogId).catch((e) => setError(e.message));
  }, [catalogId, currentUser?.role]);
  useEffect(() => {
    if (currentUser?.role === "Admin" && selectedId)
      loadDrafts(selectedId).catch((e) => setError(e.message));
  }, [selectedId, currentUser?.role, draftPage]);
  useEffect(() => {
    setDraftId((id) =>
      drafts.some(
        (draft) =>
          draft.id === id &&
          draft.productId === selectedId &&
          draft.language.toLowerCase() === language,
      )
        ? id
        : "",
    );
    setEditingDraft(false);
  }, [language, selectedId]);
  useEffect(() => setEditingDraft(false), [draft?.id]);

  const workspaceRef = useRef({ productId: selectedId, editing: editingDraft });
  useEffect(() => {
    workspaceRef.current = { productId: selectedId, editing: editingDraft };
  }, [selectedId, editingDraft]);
  const {
    jobs,
    connectionError: jobConnectionError,
    enqueue,
    cancel: cancelJob,
  } = useGenerationJobs(
    API,
    currentUser?.role === "Admin" ? selectedId : "",
    (job) => {
      if (workspaceRef.current.productId === job.productId) {
        void loadDrafts(job.productId, 1)
          .then(() => {
            const current = workspaceRef.current;
            if (
              job.draftId &&
              !current.editing &&
              current.productId === job.productId
            )
              setDraftId(job.draftId);
          })
          .catch((error) => toast.error((error as Error).message));
      }
      toast.success("Draft generated and ready for review");
    },
  );
  const generating = jobs.some(jobIsActive);
  const loadKnowledgeDocuments = async (productId: string) => {
    setKnowledgeDocuments(
      await request<KnowledgeDocument[]>(
        `/api/products/${productId}/documents`,
      ),
    );
  };
  const openGenerate = async () => {
    if (!selected) return;
    setDialog("generate");
    setError("");
    setFieldErrors({});
    try {
      await loadKnowledgeDocuments(selected.id);
    } catch (e) {
      reportError(e);
    }
  };
  useEffect(() => {
    if (
      !selectedId ||
      !knowledgeDocuments.some(
        (document) =>
          document.status === 0 ||
          String(document.status).toLowerCase() === "pending",
      )
    )
      return;
    const controller = new AbortController();
    const timer = setTimeout(() => {
      request<KnowledgeDocument[]>(`/api/products/${selectedId}/documents`, {
        signal: controller.signal,
      })
        .then(setKnowledgeDocuments)
        .catch((error) => {
          if (!controller.signal.aborted) toast.error(error.message);
        });
    }, 1500);
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [selectedId, knowledgeDocuments]);
  const uploadKnowledge = async () => {
    if (!selected || !knowledgeFile) return;
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      const data = new FormData();
      data.append("file", knowledgeFile);
      data.append("productId", selected.id);
      const response = await fetch(`${API}/api/document-jobs`, {
        method: "POST",
        credentials: "include",
        body: data,
      });
      if (!response.ok) {
        const problem = await response.json().catch(() => null);
        throw new Error(problem?.detail ?? "Knowledge upload failed.");
      }
      await loadKnowledgeDocuments(selected.id);
      setKnowledgeFile(null);
      toast.success("Knowledge document uploaded");
    } catch (e) {
      reportError(e);
      toast.error("Knowledge upload failed");
    } finally {
      setBusy(false);
    }
  };
  const deleteKnowledge = async (document: KnowledgeDocumentView) => {
    if (
      !selected ||
      !(await confirm({
        title: "Remove knowledge source?",
        description: `Remove ${document.fileName} from this product’s knowledge? Existing draft evidence snapshots will be retained.`,
        actionLabel: "Remove source",
        destructive: true,
      }))
    )
      return;
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      await request<void>(
        `/api/products/${selected.id}/documents/${document.id}`,
        { method: "DELETE" },
      );
      await loadKnowledgeDocuments(selected.id);
      toast.success("Knowledge document removed");
    } catch (e) {
      reportError(e);
      toast.error("Could not remove document");
    } finally {
      setBusy(false);
    }
  };
  const supersedeKnowledge = async (
    documentId: string,
    replacementDocumentId: string,
  ) => {
    if (!selected) return;
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      await request(
        `/api/products/${selected.id}/documents/${documentId}/supersede`,
        { method: "POST", body: JSON.stringify({ replacementDocumentId }) },
      );
      await loadKnowledgeDocuments(selected.id);
      toast.success(
        "Old source superseded; future retrieval uses active revisions",
      );
    } catch (error) {
      setError((error as Error).message);
    } finally {
      setBusy(false);
    }
  };
  const generate = async () => {
    if (!selected || generating) return;
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      await enqueue({ language, retrievalMode, includeFacts, topK, model });
      setDialog(null);
      toast.success("Generation queued");
    } catch (error) {
      setError((error as Error).message);
      toast.error("Could not queue generation");
    } finally {
      setBusy(false);
    }
  };
  const review = async (action: "approve" | "approve-publish" | "reject") => {
    if (!draft) return;
    const acknowledgeWarnings =
      action !== "reject" &&
      Boolean(
        draft.review?.requiresAcknowledgement ??
        draft.review?.claims.some((claim) => claim.status !== "Supported"),
      );
    if (
      acknowledgeWarnings &&
      !(await confirm({
        title: "Approve flagged draft?",
        description: `“${draft.title}” contains claims that need review. By approving, you acknowledge that you inspected the saved evidence and accept this version.`,
        actionLabel: "Acknowledge & approve",
        cancelLabel: "Keep reviewing",
      }))
    )
      return;
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      const updated = await request<Draft>(
        `/api/drafts/${draft.id}/${action === "reject" ? "reject" : "approve"}`,
        {
          method: "POST",
          body: JSON.stringify({
            acknowledgeWarnings,
            version: draft.version,
            publish: action === "approve-publish",
          }),
        },
      );
      setDrafts((items) =>
        items.map((x) =>
          x.id === updated.id
            ? updated
            : updated.isCurrent && x.language === updated.language
              ? {
                  ...x,
                  isCurrent: false,
                  version: x.isCurrent ? x.version + 1 : x.version,
                }
              : x,
        ),
      );
      toast.success(
        action === "approve-publish"
          ? "Draft approved and published"
          : action === "approve"
            ? "Draft approved"
            : "Draft rejected",
      );
    } catch (e) {
      reportError(e);
      toast.error("Draft review failed");
    } finally {
      setBusy(false);
    }
  };
  const makeCurrent = async (draftToPublish: Draft) => {
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      const updated = await request<Draft>(
        `/api/drafts/${draftToPublish.id}/current`,
        {
          method: "POST",
          body: JSON.stringify({ version: draftToPublish.version }),
        },
      );
      setDrafts((items) =>
        items.map((x) =>
          x.id === updated.id
            ? updated
            : x.productId === updated.productId &&
                x.language === updated.language
              ? {
                  ...x,
                  isCurrent: false,
                  version: x.isCurrent ? x.version + 1 : x.version,
                }
              : x,
        ),
      );
      setDraftId(updated.id);
      toast.success("Published version updated");
    } catch (e) {
      reportError(e);
      toast.error("Could not update current draft");
    } finally {
      setBusy(false);
    }
  };
  const reviewMany = async (
    draftsToReview: Draft[],
    action: "approve" | "reject",
    clearSelection: () => void,
  ) => {
    if (draftsToReview.length === 0) return;
    if (
      action !== "reject" &&
      draftsToReview.some(
        (item) =>
          item.review?.requiresAcknowledgement ??
          item.review?.claims.some((claim) => claim.status !== "Supported"),
      )
    ) {
      toast.error(
        "Open drafts with claim warnings and approve them individually after inspecting the evidence.",
      );
      return;
    }
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      await Promise.all(
        draftsToReview.map((item) =>
          request<Draft>(`/api/drafts/${item.id}/${action}`, {
            method: "POST",
            body: JSON.stringify({ version: item.version }),
          }),
        ),
      );
      if (selected) await loadDrafts(selected.id);
      clearSelection();
    } catch (e) {
      reportError(e);
      if (selected) await loadDrafts(selected.id).catch(() => undefined);
    } finally {
      setBusy(false);
    }
  };
  const viewDraft = async (id: string, targetLanguage: string) => {
    if (!(await canLeaveDraft())) return;
    try {
      if (!drafts.some((item) => item.id === id)) {
        const [loaded, audit] = await Promise.all([
          request<Draft>(`/api/drafts/${id}`),
          request<Generation>(`/api/drafts/${id}/generation`),
        ]);
        if (loaded.productId !== selectedId) return;
        setDrafts((items) => [...items, loaded]);
        setGenerations((items) => ({ ...items, [id]: audit }));
      }
      pushNavigation.current = true;
      setEditingDraft(false);
      setLanguage(targetLanguage === "en" ? "en" : "de");
      setDraftId(id);
    } catch (error) {
      reportError(error);
    }
  };
  const copyDraft = async (revision?: number) => {
    if (!draft || !(await canLeaveDraft())) return;
    setBusy(true);
    setError("");
    try {
      const copy = await request<Draft>(`/api/drafts/${draft.id}/copy`, {
        method: "POST",
        body: JSON.stringify({ revision }),
      });
      await loadDrafts(copy.productId, 1);
      setDraftId(copy.id);
      setEditingDraft(false);
      toast.success(
        revision === undefined
          ? "Editable copy created"
          : "Revision restored as editable copy",
      );
    } catch (error) {
      reportError(error);
    } finally {
      setBusy(false);
    }
  };
  const beginEditDraft = () => {
    if (!draft) return;
    setEditVersion(draft.version);
    setDraftForm({
      title: draft.title,
      shortDescription: draft.shortDescription,
      longDescription: draft.longDescription,
      highlights: draft.highlights.join("\n"),
    });
    setEditingDraft(true);
  };
  const saveDraft = async () => {
    if (!draft) return;
    setBusy(true);
    setError("");
    setFieldErrors({});
    const highlights = draftForm.highlights
      .split("\n")
      .map((x) => x.trim())
      .filter(Boolean);
    try {
      const updated = await request<Draft>(`/api/drafts/${draft.id}`, {
        method: "PUT",
        body: JSON.stringify({
          ...draftForm,
          highlights,
          version: editVersion,
        }),
      });
      setDrafts((items) =>
        items.map((x) => (x.id === updated.id ? updated : x)),
      );
      setEditingDraft(false);
      toast.success("Draft saved");
    } catch (e) {
      reportError(e);
      toast.error("Could not save draft");
    } finally {
      setBusy(false);
    }
  };
  const createCatalog = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      const created = await request<Catalog>("/api/catalogs", {
        method: "POST",
        body: JSON.stringify(catalogForm),
      });
      await loadCatalogs();
      setCatalogId(created.id);
      setCatalogForm({ name: "", description: "" });
      setDialog(null);
      toast.success("Catalog created");
    } catch (e) {
      reportError(e);
      toast.error("Could not create catalog");
    } finally {
      setBusy(false);
    }
  };
  const createProduct = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError("");
    setFieldErrors({});
    const attributes = productForm.attributes;
    try {
      const created = await request<Product>("/api/products", {
        method: "POST",
        body: JSON.stringify({
          ...productForm,
          catalogId,
          categoryId: null,
          attributes,
        }),
      });
      await loadProducts(catalogId);
      await loadCatalogs();
      setProductForm({
        sku: "",
        name: "",
        brand: "",
        attributes: [] as Attribute[],
      });
      toast.success("Product added");
      if (addAnotherProduct) {
        setSelectedId("");
      } else {
        setSelectedId(created.id);
        setDialog(null);
      }
    } catch (e) {
      reportError(e);
      toast.error("Could not add product");
    } finally {
      setBusy(false);
    }
  };
  const openSourceFacts = () => {
    if (!selected) return;
    setError("");
    setFieldErrors({});
    setSourceFactsForm({
      name: selected.name,
      brand: selected.brand,
      attributes: selected.attributes.map((attribute) => ({ ...attribute })),
    });
    setDialog("facts");
  };
  const updateSourceFacts = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!selected) return;
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      const updated = await request<Product>(`/api/products/${selected.id}`, {
        method: "PUT",
        body: JSON.stringify({
          name: sourceFactsForm.name,
          brand: sourceFactsForm.brand,
          categoryId: selected.categoryId ?? null,
          attributes: sourceFactsForm.attributes,
          rowVersion: selected.rowVersion,
        }),
      });
      setProducts((items) =>
        items.map((item) => (item.id === updated.id ? updated : item)),
      );
      setDialog(null);
      toast.success("Source facts updated");
    } catch (e) {
      reportError(e);
      toast.error("Could not update source facts");
    } finally {
      setBusy(false);
    }
  };
  const pending =
    draft && draftStatusLabel(draft.status) === "In review";
  const renderDraftSelectionActions = (
    rows: Array<{ draft: Draft }>,
    clearSelection: () => void,
  ) => {
    const selectedDrafts = rows.map((row) => row.draft);
    const approvableDrafts = selectedDrafts.filter((item) =>
      draftStatusLabel(item.status) === "In review",
    );
    const rejectableDrafts = selectedDrafts.filter((item) =>
      ["In review", "Approved"].includes(draftStatusLabel(item.status)),
    );
    const onlyDraft = selectedDrafts.length === 1 ? selectedDrafts[0] : null;
    const singleApproved =
      onlyDraft && draftStatusLabel(onlyDraft.status) === "Approved"
        ? onlyDraft
        : null;

    return (
      <>
        {rejectableDrafts.length > 0 && (
          <Button
            size="sm"
            variant="outline"
            className="tablecn-reject-action"
            disabled={busy}
            onClick={() =>
              reviewMany(rejectableDrafts, "reject", clearSelection)
            }
          >
            <CircleX />
            Reject
            {rejectableDrafts.length > 1 ? ` (${rejectableDrafts.length})` : ""}
          </Button>
        )}
        {approvableDrafts.length > 0 && (
          <Button
            size="sm"
            disabled={busy}
            onClick={() =>
              reviewMany(approvableDrafts, "approve", clearSelection)
            }
          >
            <CircleCheckBig />
            Approve
            {approvableDrafts.length > 1 ? ` (${approvableDrafts.length})` : ""}
          </Button>
        )}
        {singleApproved && (
          <Button
            size="sm"
            disabled={busy || singleApproved.isCurrent}
            onClick={async () => {
              await makeCurrent(singleApproved);
              clearSelection();
            }}
          >
            <Pin />
            {singleApproved.isCurrent ? "Published" : "Publish"}
          </Button>
        )}
      </>
    );
  };
  const draftHistoryData: DraftHistoryRow[] = languageDrafts.map(
    (item) => ({
      draft: item,
      version: `Draft ${item.id.slice(0, 8)}`,
      title: item.title,
      createdAt: item.createdAt,
      status: draftStatusLabel(item.status),
    }),
  );
  const draftHistoryColumns: ColumnDef<DraftHistoryRow>[] = [
    {
      accessorKey: "version",
      header: "Version",
      meta: { label: "Version" },
      cell: ({ row }) => (
        <code className="whitespace-nowrap" title={row.original.draft.id}>{row.original.version}</code>
      ),
    },
    {
      accessorKey: "title",
      header: "Title",
      meta: { label: "Title" },
      enableHiding: false,
      cell: ({ row }) => {
        const item = row.original.draft;
        const isSelected = item.id === draft?.id;
        return (
          <button type="button" className="table-row-action" aria-current={isSelected || undefined}
            onClick={() => { if (!isSelected) void navigate(() => setDraftId(item.id)); }}>
            {item.title}
          </button>
        );
      },
    },
    {
      accessorKey: "createdAt",
      header: "Created",
      meta: { label: "Created" },
      cell: ({ row }) =>
        new Date(row.original.createdAt).toLocaleString([], {
          dateStyle: "medium",
          timeStyle: "short",
        }),
    },
    {
      accessorKey: "status",
      header: "Status",
      meta: { label: "Status" },
      cell: ({ row }) => <StatusBadge status={draftStatusLabel(row.original.draft.status)} />,
    },
    {
      id: "published",
      header: "Published",
      meta: { label: "Published" },
      enableSorting: false,
      cell: ({ row }) => {
        const item = row.original.draft;
        if (item.isCurrent)
          return <StatusBadge status="Published" />;
        if (row.original.status !== "Approved")
          return <span className="text-muted-foreground">—</span>;
        return (
          <Button
            size="sm"
            variant="outline"
            disabled={busy}
            onClick={() => makeCurrent(item)}
          >
            Make current
          </Button>
        );
      },
    },
  ];
  const logout = async () => {
    if (!(await canLeaveDraft())) return;
    setEditingDraft(false);
    await fetch(`${API}/api/auth/logout`, {
      method: "POST",
      credentials: "include",
    });
    setCurrentUser(null);
  };
  if (currentUser === undefined)
    return <div className="auth-loading" role="status">Loading Product Intelligence…</div>;
  if (currentUser === null) return <Login onLogin={setCurrentUser} />;
  if (currentUser.role !== "Admin")
    return <Storefront user={currentUser} onLogout={logout} />;

  if (!catalogId)
    return (
      <AppShell
        user={currentUser}
        onNavigate={() => setCatalogId("")}
        onLogout={logout}
      >
        <div className="admin-surface">
          {error && (
            <Alert className="m-6 border-destructive/40 text-destructive">
              <AlertDescription>{error}</AlertDescription>
            </Alert>
          )}
          <CatalogOverview
            catalogs={catalogs}
            loading={loadingCatalogs}
            onCreate={() => setDialog("catalog")}
            onOpen={(id) =>
              navigate(() => {
                setSelectedId("");
                setDraftId("");
                setCatalogId(id);
              })
            }
          />
          <Dialog
            open={dialog === "catalog"}
            onOpenChange={(open) => !open && !busy && setDialog(null)}
          >
            <DialogContent>
              <form className="grid gap-5" onSubmit={createCatalog}>
                <DialogHeader>
                  <DialogTitle>Create catalog</DialogTitle>
                  <DialogDescription>
                    Group related products into a focused collection.
                  </DialogDescription>
                </DialogHeader>
                <Label className="grid gap-2">
                  <span>Name</span>
                  <Input
                    required
                    maxLength={120}
                    value={catalogForm.name}
                    onChange={(event) =>
                      setCatalogForm((value) => ({
                        ...value,
                        name: event.target.value,
                      }))
                    }
                    placeholder="Outdoor Essentials"
                  />
                </Label>
                <Label className="grid gap-2">
                  <span>Description</span>
                  <Textarea
                    maxLength={500}
                    value={catalogForm.description}
                    onChange={(event) =>
                      setCatalogForm((value) => ({
                        ...value,
                        description: event.target.value,
                      }))
                    }
                    placeholder="What belongs in this catalog?"
                  />
                </Label>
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
                    onClick={() => setDialog(null)}
                  >
                    Cancel
                  </Button>
                  <Button disabled={busy}>
                    {busy ? "Creating…" : "Create catalog"}
                  </Button>
                </DialogFooter>
              </form>
            </DialogContent>
          </Dialog>
        </div>
      </AppShell>
    );

  if (!selectedId && activeCatalog)
    return (
      <AppShell
        user={currentUser}
        onNavigate={() =>
          navigate(() => {
            setCatalogId("");
            setSelectedId("");
          })
        }
        onLogout={logout}
      >
        <div className="admin-surface">
          {error && (
            <Alert className="m-6 border-destructive/40 text-destructive">
              <AlertDescription>{error}</AlertDescription>
            </Alert>
          )}
          <CatalogDetail
            key={`${currentUser.id}:${activeCatalog.id}`}
            api={API}
            userId={currentUser.id}
            catalog={activeCatalog}
            refreshKey={products
              .map((product) => `${product.id}:${product.updatedAt}`)
              .join("|")}
            onBack={() =>
              navigate(() => {
                setCatalogId("");
                setDraftId("");
              })
            }
            onOpenProduct={(product, reviewLanguage) =>
              navigate(() => {
                setProducts((items) => [
                  product,
                  ...items.filter((item) => item.id !== product.id),
                ]);
                setLanguage(reviewLanguage);
                setDraftPage(1);
                setDraftId("");
                setSelectedId(product.id);
              })
            }
            onAddProduct={() => setDialog("product")}
          />
          <ProductSheet
            open={dialog === "product"}
            catalogName={activeCatalog.name}
            form={productForm}
            fieldErrors={fieldErrors}
            busy={busy}
            error={error}
            addAnother={addAnotherProduct}
            onOpenChange={(open) => {
              if (!open && !busy) setDialog(null);
            }}
            onFormChange={setProductForm}
            onAddAnotherChange={setAddAnotherProduct}
            onSubmit={createProduct}
          />
        </div>
      </AppShell>
    );

  if (selected && activeCatalog)
    return (
      <AppShell
        user={currentUser}
        onNavigate={() =>
          navigate(() => {
            setCatalogId("");
            setSelectedId("");
          })
        }
        onLogout={logout}
      >
        <div className="admin-surface">
          <ProductDetail
            dirty={dirty}
            draftAudits={generations}
            progress={
              <GenerationProgress
                onOpenAudit={() => setDraftTab("audit")}
                jobs={jobs}
                error={jobConnectionError}
                onCancel={(id) => {
                  void cancelJob(id).catch((error) =>
                    toast.error((error as Error).message),
                  );
                }}
              />
            }
            product={selected}
            catalogName={activeCatalog.name}
            language={language}
            drafts={drafts.filter((item) => item.productId === selected.id)}
            languageDrafts={languageDrafts}
            draft={draft}
            draftTables={
              <Tabs
                value={draftTab}
                onValueChange={setDraftTab}
                className="mt-4"
              >
                <TabsList>
                  <TabsTrigger value="history">
                    Draft history{" "}
                    <Badge variant="secondary">{languageDrafts.length}</Badge>
                  </TabsTrigger>
                  <TabsTrigger value="comparisons">Comparisons</TabsTrigger>
                  <TabsTrigger value="audit">Model audit</TabsTrigger>
                </TabsList>
                <TabsContent value="history" className="mt-3">
                  <DataTable
                    columns={draftHistoryColumns}
                    data={draftHistoryData}
                    label="Draft history"
                    scopeDescription="Search and sort the loaded versions in the selected language."
                    pagination={{
                      label: "Draft history pages", page: draftPage, totalPages: draftPages, busy: loadingDrafts,
                      onPageChange: (page) => void navigate(() => setDraftPage(page)),
                    }}
                    getRowId={(row) => row.draft.id}
                    getRowLabel={(row) => row.title}
                    renderSelectedActions={renderDraftSelectionActions}
                    searchPlaceholder="Filter loaded drafts…"
                    emptyMessage="No draft versions found."
                  />
                </TabsContent>
                <TabsContent value="comparisons">
                  <GenerationExperiments
                    key={selected.id}
                    productId={selected.id}
                    language={language}
                    includeFacts={includeFacts}
                    topK={topK}
                    onViewDraft={viewDraft}
                  />
                </TabsContent>
                <TabsContent value="audit" className="mt-3">
                  <GenerationAudit
                    key={selected.id}
                    api={API}
                    productId={selected.id}
                    refreshKey={jobs
                      .map((job) => `${job.id}:${job.status}:${job.stage}`)
                      .join("|")}
                    selectedDraftId={draft?.id}
                    onViewDraft={viewDraft}
                  />
                </TabsContent>
              </Tabs>
            }
            editing={editingDraft}
            form={draftForm}
            generating={generating}
            loading={loadingDrafts}
            busy={busy}
            error={error}
            onBack={() => navigate(() => setSelectedId(""))}
            onLanguageChange={(value) => navigate(() => setLanguage(value))}
            onEditFacts={openSourceFacts}
            onNewDraft={openGenerate}
            onEditDraft={beginEditDraft}
            onCancelEdit={() => navigate(() => setEditingDraft(false))}
            onFormChange={setDraftForm}
            onSaveDraft={saveDraft}
            onReview={review}
            onCopy={copyDraft}
            onReload={() =>
              navigate(() => {
                void loadDrafts(selectedId)
                  .then(() => setError(""))
                  .catch(reportError);
              })
            }
          />
          <SourceFactsDialog
            open={dialog === "facts"}
            form={sourceFactsForm}
            onChange={setSourceFactsForm}
            busy={busy}
            error={error}
            fieldErrors={fieldErrors}
            onClose={() => setDialog(null)}
            onSubmit={updateSourceFacts}
          />
          <GenerationDialog
            open={dialog === "generate"}
            userId={currentUser.id}
            language={language}
            busy={busy}
            error={error}
            settings={{ model, retrievalMode, includeFacts, topK }}
            onSettingsChange={(value) => {
              setModel(value.model);
              setRetrievalMode(value.retrievalMode);
              setIncludeFacts(value.includeFacts);
              setTopK(value.topK);
            }}
            onClose={() => setDialog(null)}
            onGenerate={generate}
            documents={knowledgeDocuments}
            file={knowledgeFile}
            onFileChange={setKnowledgeFile}
            onDocumentUpdated={(updated) =>
              setKnowledgeDocuments((items) =>
                items.map((item) =>
                  item.id === updated.id ? { ...item, ...updated } : item,
                ),
              )
            }
            onUpload={uploadKnowledge}
            onRemove={deleteKnowledge}
            onSupersede={supersedeKnowledge}
          />
        </div>
      </AppShell>
    );

  return (
    <AppShell
      user={currentUser}
      onNavigate={() =>
        navigate(() => {
          setCatalogId("");
          setSelectedId("");
        })
      }
      onLogout={logout}
    >
      <div className="mx-auto grid min-h-64 max-w-xl content-center gap-4 p-6 text-center">
        {error ? (
          <Alert className="border-destructive/40 text-destructive">
            <AlertDescription>{error}</AlertDescription>
          </Alert>
        ) : (
          <p
            role="status"
            aria-live="polite"
            className="text-sm text-muted-foreground"
          >
            Loading workspace…
          </p>
        )}
        <Button
          variant="outline"
          onClick={() =>
            navigate(() => {
              setCatalogId("");
              setSelectedId("");
            })
          }
        >
          Back to catalogs
        </Button>
      </div>
    </AppShell>
  );
}

function Login({ onLogin }: { onLogin: (user: CurrentUser) => void }) {
  const [email, setEmail] = useState("admin@producthub.local");
  const [password, setPassword] = useState("Admin123!");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      onLogin(
        await request<CurrentUser>("/api/auth/login", {
          method: "POST",
          body: JSON.stringify({ email, password, rememberMe: true }),
        }),
      );
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };
  const useDemo = (role: "admin" | "viewer") => {
    setEmail(`${role}@producthub.local`);
    setPassword(role === "admin" ? "Admin123!" : "Viewer123!");
  };
  return (
    <main className="login-page">
      <section className="login-intro">
        <div className="brand-mark">PI</div>
        <p className="eyebrow">Product Intelligence Hub</p>
        <h1>Better product content starts with trustworthy facts.</h1>
        <p>
          Admins prepare and approve AI-assisted product descriptions. Catalog
          users see only the finished, approved result.
        </p>
      </section>
      <Card className="login-card">
        <p className="eyebrow">Welcome back</p>
        <h2>Sign in</h2>
        <p>Use a local demo account to enter the workspace.</p>
        {error && (
          <Alert className="error-banner" data-tone="critical">
            <AlertDescription className="text-inherit">{error}</AlertDescription>
          </Alert>
        )}
        <form onSubmit={submit}>
          <Label className="form-field">
            <span>Email</span>
            <Input
              type="email"
              autoComplete="username"
              required
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
          </Label>
          <Label className="form-field">
            <span>Password</span>
            <Input
              type="password"
              autoComplete="current-password"
              required
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
          </Label>
          <Button disabled={busy}>{busy ? "Signing in…" : "Sign in"}</Button>
        </form>
        <div className="demo-accounts">
          <Button variant="outline" onClick={() => useDemo("admin")}>
            <strong>Admin demo</strong>
            <small>Manage catalogs and content</small>
          </Button>
          <Button variant="outline" onClick={() => useDemo("viewer")}>
            <strong>Viewer demo</strong>
            <small>Browse approved products</small>
          </Button>
        </div>
      </Card>
    </main>
  );
}

function Storefront({
  user,
  onLogout,
}: {
  user: CurrentUser;
  onLogout: () => void;
}) {
  const [catalogs, setCatalogs] = useState<Catalog[]>([]);
  const [catalogId, setCatalogId] = useState(
    () => new URLSearchParams(location.search).get("catalog") ?? "",
  );
  const [products, setProducts] = useState<StorefrontProduct[]>([]);
  const [language, setLanguage] = useState<"de" | "en">(() =>
    new URLSearchParams(location.search).get("language") === "en" ? "en" : "de",
  );
  const [error, setError] = useState("");
  const [loadingCatalogs, setLoadingCatalogs] = useState(true);
  const [loadingProducts, setLoadingProducts] = useState(false);
  useEffect(() => {
    const controller = new AbortController();
    request<Catalog[]>("/api/catalogs", { signal: controller.signal })
      .then((data) => {
        setCatalogs(data);
        setCatalogId((id) =>
          data.some((catalog) => catalog.id === id) ? id : (data[0]?.id ?? ""),
        );
      })
      .catch((e) => { if (!controller.signal.aborted) setError(e.message); })
      .finally(() => { if (!controller.signal.aborted) setLoadingCatalogs(false); });
    return () => controller.abort();
  }, []);
  const [viewerPage, setViewerPage] = useState(1);
  const [viewerTotal, setViewerTotal] = useState<number>();
  const active = catalogs.find((catalog) => catalog.id === catalogId);
  const catalogTotal = active?.productCount;
  useEffect(() => {
    const controller = new AbortController();
    if (catalogId) {
      setProducts([]);
      setError("");
      setLoadingProducts(true);
      fetch(
        `${API}/api/storefront/catalogs/${catalogId}/products?language=${language}&page=${viewerPage}&pageSize=24`,
        { credentials: "include", signal: controller.signal },
      )
        .then(async (response) => {
          if (!response.ok)
            throw new Error("Could not load published products.");
          const products: StorefrontProduct[] = await response.json();
          if (controller.signal.aborted) return;
          const count = response.headers.get("X-Total-Count");
          const total = count === null ? (catalogTotal ?? products.length) : Number(count);
          const lastPage = Math.max(1, Math.ceil(total / 24));
          setViewerTotal(total);
          if (viewerPage > lastPage) {
            setViewerPage(lastPage);
          } else {
            setProducts(products);
          }
        })
        .catch((error) => {
          if (!controller.signal.aborted) setError(error.message);
        })
        .finally(() => {
          if (!controller.signal.aborted) setLoadingProducts(false);
        });
    } else setLoadingProducts(false);
    return () => controller.abort();
  }, [catalogId, catalogTotal, language, viewerPage]);
  useEffect(() => {
    const url = new URL(location.href);
    url.searchParams.set("catalog", catalogId);
    url.searchParams.set("language", language);
    history.replaceState(null, "", url);
  }, [catalogId, language]);
  const text =
    language === "de"
      ? {
          catalog: "Produktkatalog",
          viewer: "Katalogansicht",
          signout: "Abmelden",
          products: "Produkte",
          loading: "Produkte werden geladen…",
          empty: "Keine Produkte verfügbar",
          page: "Seite",
          of: "von",
          previous: "Vorherige",
          next: "Nächste",
          waiting:
            "Für dieses Produkt gibt es noch keine freigegebene deutsche Beschreibung.",
          badge: "Deutsche Beschreibung fehlt",
          facts: "Produktdaten",
        }
      : {
          catalog: "Product catalog",
          viewer: "Catalog viewer",
          signout: "Sign out",
          products: "products",
          loading: "Loading products…",
          empty: "No products available",
          page: "Page",
          of: "of",
          previous: "Previous",
          next: "Next",
          waiting:
            "This product does not yet have an approved English description.",
          badge: "English description missing",
          facts: "Product facts",
        };
  return (
    <ViewerDashboard
      user={user}
      catalogs={catalogs}
      catalogId={catalogId}
      activeCatalog={active}
      products={products}
      language={language}
      error={error}
      loading={loadingCatalogs || loadingProducts}
      text={text}
      page={viewerPage}
      total={viewerTotal ?? catalogTotal ?? 0}
      onPageChange={setViewerPage}
      onCatalogChange={(id) => {
        if (id !== catalogId) setViewerTotal(undefined);
        setCatalogId(id);
        setViewerPage(1);
      }}
      onLanguageChange={(value) => {
        setLanguage(value);
        setViewerPage(1);
      }}
      onLogout={onLogout}
    />
  );
}

createRoot(document.getElementById("root")!).render(
  <React.StrictMode>
    <ConfirmationProvider>
      <App />
    </ConfirmationProvider>
    <Toaster theme="system" richColors position="top-right" />
  </React.StrictMode>,
);
