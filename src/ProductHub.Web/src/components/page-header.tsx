import { Fragment, type ReactNode } from "react";
import { Plus } from "lucide-react";
import { Breadcrumb, BreadcrumbItem, BreadcrumbList, BreadcrumbPage, BreadcrumbSeparator } from "@/components/ui/breadcrumb";
import { Button } from "@/components/ui/button";

type Crumb = string | { label: string; onClick: () => void };
type PageHeaderProps = {
  breadcrumbs?: Crumb[];
  title: string;
  subtitle?: string;
  action?: { label: string; onClick: () => void; icon?: ReactNode };
};

export function PageHeader({ breadcrumbs = [], title, subtitle, action }: PageHeaderProps) {
  const crumbs = breadcrumbs.filter(Boolean);
  return (
    <header className="page-header">
      {crumbs.length > 0 && (
        <Breadcrumb>
          <BreadcrumbList>
            {crumbs.map((item, index) => (
              <Fragment key={index}>
                {index > 0 && <BreadcrumbSeparator />}
                <BreadcrumbItem>
                  {typeof item !== "string" ? (
                    <button type="button" className="breadcrumb-button" onClick={item.onClick}>
                      {item.label}
                    </button>
                  ) : index === crumbs.length - 1 ? (
                    <BreadcrumbPage>{item}</BreadcrumbPage>
                  ) : (
                    <span>{item}</span>
                  )}
                </BreadcrumbItem>
              </Fragment>
            ))}
          </BreadcrumbList>
        </Breadcrumb>
      )}
      <div className="page-title-row">
        <h1>{title}</h1>
        {action && (
          <Button type="button" className="h-auto min-h-9 max-w-full whitespace-normal text-left" onClick={action.onClick}>
            {action.icon ?? <Plus />}{action.label}
          </Button>
        )}
      </div>
      {subtitle && <p className="page-subtitle">{subtitle}</p>}
    </header>
  );
}
