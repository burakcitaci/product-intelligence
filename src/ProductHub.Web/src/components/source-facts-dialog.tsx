import type { Attribute } from "@/lib/contracts";
import { FactsEditor, FieldError } from "@/components/facts-editor";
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

type Form = { name: string; brand: string; attributes: Attribute[] };
export function SourceFactsDialog({
  open,
  form,
  onChange,
  busy,
  error,
  fieldErrors,
  onClose,
  onSubmit,
}: {
  open: boolean;
  form: Form;
  onChange: (form: Form) => void;
  busy: boolean;
  error: string;
  fieldErrors: Record<string, string[]>;
  onClose: () => void;
  onSubmit: (event: React.FormEvent) => void;
}) {
  return (
    <Dialog
      open={open}
      onOpenChange={(value) => {
        if (!value && !busy) onClose();
      }}
    >
      <DialogContent className="max-h-[calc(100dvh-2rem)] overflow-y-auto">
        <form className="grid gap-5" onSubmit={onSubmit}>
          <DialogHeader>
            <DialogTitle>Edit source facts</DialogTitle>
            <DialogDescription>
              Maintain the verified specifications used for generation.
            </DialogDescription>
          </DialogHeader>
          <div className="grid gap-4 sm:grid-cols-2">
            <div className="grid gap-2">
              <Label htmlFor="source-product-name">Product name</Label>
              <Input
                id="source-product-name"
                required
                maxLength={200}
                value={form.name}
                onChange={(event) =>
                  onChange({ ...form, name: event.target.value })
                }
                aria-invalid={Boolean(fieldErrors.name)}
              />
              <FieldError errors={fieldErrors} name="name" />
            </div>
            <div className="grid gap-2">
              <Label htmlFor="source-brand">Brand</Label>
              <Input
                id="source-brand"
                required
                maxLength={100}
                value={form.brand}
                onChange={(event) =>
                  onChange({ ...form, brand: event.target.value })
                }
                aria-invalid={Boolean(fieldErrors.brand)}
              />
              <FieldError errors={fieldErrors} name="brand" />
            </div>
          </div>
          <FactsEditor
            value={form.attributes}
            onChange={(attributes) => onChange({ ...form, attributes })}
            disabled={busy}
          />
          <FieldError errors={fieldErrors} name="attributes" />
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
              onClick={onClose}
            >
              Cancel
            </Button>
            <Button disabled={busy}>
              {busy ? "Saving…" : "Save source facts"}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
