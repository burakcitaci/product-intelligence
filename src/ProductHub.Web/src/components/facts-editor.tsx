import { Plus, Trash2 } from "lucide-react";
import type { Attribute } from "@/lib/contracts";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";

export function FactsEditor({
  value,
  onChange,
  disabled = false,
}: {
  value: Attribute[];
  onChange: (value: Attribute[]) => void;
  disabled?: boolean;
}) {
  function update(index: number, field: keyof Attribute, text: string) {
    onChange(
      value.map((row, position) =>
        position === index ? { ...row, [field]: text } : row,
      ),
    );
  }
  return (
    <fieldset disabled={disabled} className="grid min-w-0 gap-3">
      <legend className="mb-2 text-sm font-medium">Source facts</legend>
      <p className="text-xs text-muted-foreground">
        Add a name and value for each verified specification. Units are
        optional.
      </p>
      {value.map((row, index) => (
        <div className="grid grid-cols-[1fr_1fr_5rem_auto] gap-2" key={index}>
          <Input
            aria-label={`Fact ${index + 1} name`}
            placeholder="Capacity"
            required
            maxLength={100}
            value={row.name}
            onChange={(event) => update(index, "name", event.target.value)}
          />
          <Input
            aria-label={`Fact ${index + 1} value`}
            placeholder="750"
            required
            maxLength={500}
            value={row.value}
            onChange={(event) => update(index, "value", event.target.value)}
          />
          <Input
            aria-label={`Fact ${index + 1} unit`}
            placeholder="ml"
            maxLength={30}
            value={row.unit ?? ""}
            onChange={(event) => update(index, "unit", event.target.value)}
          />
          <Button
            type="button"
            variant="ghost"
            size="icon"
            aria-label={`Remove fact ${index + 1}`}
            onClick={() =>
              onChange(value.filter((_, position) => position !== index))
            }
          >
            <Trash2 />
          </Button>
        </div>
      ))}
      <Button
        type="button"
        variant="outline"
        className="justify-self-start"
        onClick={() => onChange([...value, { name: "", value: "", unit: "" }])}
      >
        <Plus />
        Add fact
      </Button>
    </fieldset>
  );
}

export function FieldError({
  errors,
  name,
}: {
  errors?: Record<string, string[]>;
  name: string;
}) {
  const messages = Object.entries(errors ?? {})
    .filter(([key]) => key.toLowerCase() === name.toLowerCase())
    .flatMap(([, values]) => values);
  return messages.length ? (
    <p role="alert" className="text-xs text-destructive">
      {messages.join(" ")}
    </p>
  ) : null;
}
