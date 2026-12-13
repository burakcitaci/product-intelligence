import { useRef, useState } from "react";
import { request } from "@/lib/api";
import { Button } from "@/components/ui/button";

type Impact = { id: string; title: string; language: string };
export function SourceImpact({
  productId,
  documentId,
}: {
  productId: string;
  documentId: string;
}) {
  const [items, setItems] = useState<Impact[]>();
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [queued, setQueued] = useState(false);
  const key = useRef(crypto.randomUUID());
  async function load() {
    setBusy(true);
    setError("");
    try {
      setItems(
        await request<Impact[]>(
          `/api/products/${productId}/documents/${documentId}/impact`,
        ),
      );
    } catch (error) {
      setError((error as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <details
      className="mt-2 text-xs"
      onToggle={(event) => {
        if (event.currentTarget.open && !items && !busy) void load();
      }}
    >
      <summary className="cursor-pointer font-medium">
        Published content using this source
      </summary>
      {error && (
        <p role="alert" className="mt-2 text-destructive">
          {error}
          <Button type="button" variant="ghost" size="sm" onClick={load}>
            Retry
          </Button>
        </p>
      )}
      {busy && <p role="status">Loading…</p>}
      {items && (
        <div className="mt-2 grid gap-2">
          {items.length ? (
            items.map((item) => (
              <p key={item.id}>
                {item.language.toUpperCase()} · {item.title}
              </p>
            ))
          ) : (
            <p>No published descriptions depend on this source.</p>
          )}
          {items.length > 0 && (
            <Button
              type="button"
              variant="outline"
              size="sm"
              disabled={busy || queued}
              onClick={async () => {
                setBusy(true);
                setError("");
                try {
                  await request(
                    `/api/products/${productId}/documents/${documentId}/regenerate`,
                    {
                      method: "POST",
                      headers: { "Idempotency-Key": key.current },
                    },
                  );
                  setQueued(true);
                } catch (error) {
                  setError((error as Error).message);
                } finally {
                  setBusy(false);
                }
              }}
            >
              {queued
                ? "Replacement drafts queued"
                : "Regenerate affected descriptions"}
            </Button>
          )}
        </div>
      )}
    </details>
  );
}
