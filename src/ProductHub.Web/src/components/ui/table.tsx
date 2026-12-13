import * as React from "react";
import { ChevronLeft, ChevronRight } from "lucide-react";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";

function Table({
  className,
  label,
  density = "standard",
  ...props
}: React.ComponentProps<"table"> & {
  label: string;
  density?: "compact" | "standard";
}) {
  return (
    <div data-slot="table-container" data-density={density} role="region" aria-label={label} tabIndex={0}>
      <table data-slot="table" className={cn("w-full caption-bottom text-sm", className)} {...props} />
    </div>
  );
}

function TableHeader({ className, ...props }: React.ComponentProps<"thead">) {
  return <thead data-slot="table-header" className={className} {...props} />;
}

function TableBody({ className, ...props }: React.ComponentProps<"tbody">) {
  return <tbody data-slot="table-body" className={className} {...props} />;
}

function TableRow({ className, ...props }: React.ComponentProps<"tr">) {
  return <tr data-slot="table-row" className={className} {...props} />;
}

function TableHead({ className, ...props }: React.ComponentProps<"th">) {
  return <th data-slot="table-head" scope="col" className={className} {...props} />;
}

function TableCell({ className, ...props }: React.ComponentProps<"td">) {
  return <td data-slot="table-cell" className={className} {...props} />;
}

type TablePaginationProps = {
  label: string;
  summary: string;
  page: number;
  totalPages: number;
  busy?: boolean;
  onPageChange: (page: number) => void;
};

function TablePagination({ label, summary, page, totalPages, busy, onPageChange }: TablePaginationProps) {
  const last = Math.max(1, totalPages);
  const firstVisible = Math.max(1, Math.min(page - 2, last - 4));
  const lastVisible = Math.min(last, firstVisible + 4);
  const pages = Array.from({ length: lastVisible - firstVisible + 1 }, (_, index) => firstVisible + index);
  const goTo = (target: number) => {
    if (!busy && target >= 1 && target <= last && target !== page) onPageChange(target);
  };

  return (
    <div className="table-footer">
      <span aria-live="polite">{summary} · Page {page} of {last}</span>
      {last > 1 && (
        <nav className="table-pagination" aria-label={label} aria-busy={busy}>
          <Button type="button" size="sm" variant="outline" aria-label="Previous page" title="Previous page"
            aria-disabled={busy || page <= 1} onClick={() => goTo(page - 1)}>
            <ChevronLeft />
          </Button>
          {pages.map((number) => (
            <Button key={number} type="button" size="sm" variant={number === page ? "secondary" : "outline"}
              aria-current={number === page ? "page" : undefined} aria-label={`Page ${number}`}
              aria-disabled={busy || number === page} onClick={() => goTo(number)}>
              {number}
            </Button>
          ))}
          <Button type="button" size="sm" variant="outline" aria-label="Next page" title="Next page"
            aria-disabled={busy || page >= last} onClick={() => goTo(page + 1)}>
            <ChevronRight />
          </Button>
        </nav>
      )}
    </div>
  );
}

export { Table, TableBody, TableCell, TableHead, TableHeader, TablePagination, TableRow };
