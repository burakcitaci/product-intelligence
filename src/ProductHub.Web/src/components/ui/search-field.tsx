import { useRef } from "react";
import { Search, X } from "lucide-react";
import { Input } from "@/components/ui/input";
import { cn } from "@/lib/utils";

type SearchFieldProps = {
  value: string;
  onChange: (value: string) => void;
  placeholder?: string;
  label?: string;
  className?: string;
};

export function SearchField({ value, onChange, placeholder = "Search…", label = placeholder, className }: SearchFieldProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  return (
    <div className={cn("workspace-search", className)}>
      <Search size={16} aria-hidden="true" />
      <Input ref={inputRef} value={value} onChange={(event) => onChange(event.target.value)} placeholder={placeholder}
        aria-label={label} className="pl-9 pr-9" />
      {value && (
        <button type="button" onClick={() => {
          inputRef.current?.focus();
          onChange("");
        }} aria-label="Clear search">
          <X size={16} />
        </button>
      )}
    </div>
  );
}
