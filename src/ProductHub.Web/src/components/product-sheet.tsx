import { FactsEditor, FieldError } from "@/components/facts-editor";
import type { Attribute } from "@/lib/contracts";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetFooter,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import { Textarea } from "@/components/ui/textarea";

type ProductForm = {
  sku: string;
  name: string;
  brand: string;
  attributes: Attribute[];
};

export function ProductSheet({
  open,
  catalogName,
  form,
  busy,
  error,
  fieldErrors,
  addAnother,
  onOpenChange,
  onFormChange,
  onAddAnotherChange,
  onSubmit,
}: {
  open: boolean;
  catalogName: string;
  form: ProductForm;
  busy: boolean;
  error: string;
  fieldErrors?: Record<string, string[]>;
  addAnother: boolean;
  onOpenChange: (open: boolean) => void;
  onFormChange: (form: ProductForm) => void;
  onAddAnotherChange: (checked: boolean) => void;
  onSubmit: (event: React.FormEvent) => void;
}) {
  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent>
        <form className="flex min-h-0 flex-1 flex-col" onSubmit={onSubmit}>
          <SheetHeader>
            <SheetTitle>Add product</SheetTitle>
            <SheetDescription>
              Add verified product information to {catalogName}.
            </SheetDescription>
          </SheetHeader>
          <div className="grid flex-1 gap-4 overflow-y-auto p-5">
            <div className="grid gap-3 sm:grid-cols-2">
              <Label className="grid gap-2">
                <span>SKU</span>
                <Input
                  required
                  aria-invalid={Boolean(fieldErrors?.sku)}
                  value={form.sku}
                  onChange={(event) =>
                    onFormChange({ ...form, sku: event.target.value })
                  }
                />
                <FieldError errors={fieldErrors} name="sku" />
              </Label>
              <Label className="grid gap-2">
                <span>Brand</span>
                <Input
                  required
                  aria-invalid={Boolean(fieldErrors?.brand)}
                  value={form.brand}
                  onChange={(event) =>
                    onFormChange({ ...form, brand: event.target.value })
                  }
                />
                <FieldError errors={fieldErrors} name="brand" />
              </Label>
            </div>
            <Label className="grid gap-2">
              <span>Product name</span>
              <Input
                required
                aria-invalid={Boolean(fieldErrors?.name)}
                value={form.name}
                onChange={(event) =>
                  onFormChange({ ...form, name: event.target.value })
                }
              />
              <FieldError errors={fieldErrors} name="name" />
            </Label>
            <FactsEditor
              value={form.attributes}
              onChange={(attributes) => onFormChange({ ...form, attributes })}
              disabled={busy}
            />
            <FieldError errors={fieldErrors} name="attributes" />
            <Label className="flex min-h-9 cursor-pointer items-center gap-2.5 rounded-md border p-2.5">
              <input
                type="checkbox"
                className="size-4 accent-primary"
                checked={addAnother}
                onChange={(event) => onAddAnotherChange(event.target.checked)}
              />
              <span>
                <strong className="block text-sm">Add another</strong>
                <small className="font-normal text-muted-foreground">
                  Keep this drawer open after saving.
                </small>
              </span>
            </Label>
            {error && (
              <Alert className="border-destructive/40 text-destructive">
                <AlertDescription>{error}</AlertDescription>
              </Alert>
            )}
          </div>
          <SheetFooter>
            <Button
              type="button"
              variant="outline"
              disabled={busy}
              onClick={() => onOpenChange(false)}
            >
              Cancel
            </Button>
            <Button disabled={busy}>{busy ? "Adding…" : "Add product"}</Button>
          </SheetFooter>
        </form>
      </SheetContent>
    </Sheet>
  );
}
