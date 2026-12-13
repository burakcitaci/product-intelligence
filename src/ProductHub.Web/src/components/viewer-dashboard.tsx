import React from "react";
import { AccountMenu, Brand, EmptyState, PageLayout } from "@/components/workspace";
import { Package2 } from "lucide-react";

import { PageHeader } from "@/components/page-header";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarHeader,
  SidebarInset,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarProvider,
  SidebarTrigger,
} from "@/components/ui/sidebar";

type CatalogView = {
  id: string;
  name: string;
  description: string;
  productCount: number;
};
type ProductView = {
  id: string;
  sku: string;
  name: string;
  brand: string;
  attributes: Array<{ name: string; value: string; unit?: string }>;
  approvedContent?: {
    title: string;
    shortDescription: string;
    highlights: string[];
  };
};
type Copy = {
  catalog: string;
  viewer: string;
  signout: string;
  products: string;
  loading: string;
  empty: string;
  page: string;
  of: string;
  previous: string;
  next: string;
  waiting: string;
  badge: string;
  facts: string;
};

export function ViewerDashboard({
  page,
  total,
  onPageChange,
  user,
  catalogs,
  catalogId,
  activeCatalog,
  products,
  language,
  error,
  loading,
  text,
  onCatalogChange,
  onLanguageChange,
  onLogout,
}: {
  page: number;
  total: number;
  onPageChange: (page: number) => void;
  user: { displayName: string; email: string };
  catalogs: CatalogView[];
  catalogId: string;
  activeCatalog?: CatalogView;
  products: ProductView[];
  language: "de" | "en";
  error: string;
  loading: boolean;
  text: Copy;
  onCatalogChange: (id: string) => void;
  onLanguageChange: (language: "de" | "en") => void;
  onLogout: () => void;
}) {
  return (
    <SidebarProvider>
      <Sidebar>
        <SidebarHeader>
          <Brand subtitle={text.viewer} />
        </SidebarHeader>
        <SidebarContent>
          <p className="px-3 pb-1 text-[11px] font-semibold uppercase tracking-wide text-muted-foreground">
            {text.catalog}
          </p>
          <SidebarMenu>
            {catalogs.map((catalog) => (
              <SidebarMenuItem key={catalog.id}>
                <SidebarMenuButton
                  active={catalog.id === catalogId}
                  onClick={() => onCatalogChange(catalog.id)}
                >
                  <Package2 className="size-4" />
                  <span className="min-w-0 flex-1 truncate">
                    {catalog.name}
                  </span>
                  <span className="text-xs text-muted-foreground">
                    {catalog.productCount}
                  </span>
                </SidebarMenuButton>
              </SidebarMenuItem>
            ))}
          </SidebarMenu>
        </SidebarContent>
        <SidebarFooter>
          <AccountMenu user={user} onLogout={onLogout} label={text.signout} />
        </SidebarFooter>
      </Sidebar>
      <SidebarInset className="app-shell-main">
        <div className="workspace-mobile-bar">
          <SidebarTrigger />
          <Brand subtitle={text.viewer} />
        </div>
        <PageLayout>
          <PageHeader
            breadcrumbs={[text.catalog, activeCatalog?.name ?? ""]}
            title={activeCatalog?.name ?? text.catalog}
            subtitle={activeCatalog?.description}
          />
          <div className="mt-4 flex items-center justify-between gap-3">
            <span className="text-xs text-muted-foreground">
              {loading ? text.loading : error ? "" : `${total} ${text.products}`}
            </span>
            <div
              className="flex rounded-md border bg-card p-0.5"
              role="group"
              aria-label="Content language"
            >
              <Button
                size="sm"
                variant={language === "de" ? "secondary" : "ghost"}
                aria-pressed={language === "de"}
                onClick={() => onLanguageChange("de")}
              >
                DE
              </Button>
              <Button
                size="sm"
                variant={language === "en" ? "secondary" : "ghost"}
                aria-pressed={language === "en"}
                onClick={() => onLanguageChange("en")}
              >
                EN
              </Button>
            </div>
          </div>
          {error ? (
            <Alert className="mt-4 border-destructive/40 text-destructive">
              <AlertDescription>{error}</AlertDescription>
            </Alert>
          ) : loading ? (
            <div className="mt-4 grid gap-4 sm:grid-cols-2 xl:grid-cols-3" aria-label={text.loading} aria-busy="true">
              {[1, 2, 3].map((item) => <Card key={item} className="min-h-36 bg-muted" />)}
            </div>
          ) : products.length === 0 ? (
            <EmptyState icon={<Package2 />} title={text.empty} />
          ) : (
            <div className="mt-4 grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
              {products.map((product) => (
                <Card className="gap-3 p-4 shadow-none" key={product.id}>
                  <div className="flex items-start gap-3">
                    <span className="grid size-9 shrink-0 place-items-center rounded-md border bg-muted text-xs font-semibold">
                      {product.name.slice(0, 2).toUpperCase()}
                    </span>
                    <div className="min-w-0">
                      <p className="truncate text-xs text-muted-foreground">
                          {product.brand} · <code>{product.sku}</code>
                      </p>
                      <h2 className="mt-0.5 text-sm font-semibold">
                        {product.approvedContent?.title ?? product.name}
                      </h2>
                    </div>
                  </div>
                  <p className="text-sm leading-5 text-muted-foreground">
                    {product.approvedContent?.shortDescription ?? text.waiting}
                  </p>
                  {product.approvedContent ? (
                    <ul className="grid gap-1.5 border-t pt-3">
                      {product.approvedContent.highlights.map((highlight) => (
                        <li className="text-xs leading-5" key={highlight}>
                          • {highlight}
                        </li>
                      ))}
                    </ul>
                  ) : (
                    <Badge tone="unavailable">
                      {text.badge}
                    </Badge>
                  )}
                  <details className="border-t pt-3 text-sm">
                    <summary className="cursor-pointer text-xs font-medium">
                      {text.facts}
                    </summary>
                    <dl className="mt-2 grid grid-cols-2 gap-x-3 gap-y-1.5 text-xs">
                      {product.attributes.map((attribute) => (
                        <React.Fragment key={attribute.name}>
                          <dt className="text-muted-foreground">
                            {attribute.name}
                          </dt>
                          <dd className="m-0 text-right font-medium">
                            {attribute.value}
                            {attribute.unit ? ` ${attribute.unit}` : ""}
                          </dd>
                        </React.Fragment>
                      ))}
                    </dl>
                  </details>
                </Card>
              ))}
            </div>
          )}
          {!error && total > 24 && <div className="table-footer mt-4">
            <span>
              {text.page} {page} {text.of} {Math.max(1, Math.ceil(total / 24))}
            </span>
            <div className="flex gap-2">
              <Button
                variant="outline"
                size="sm"
                aria-disabled={loading || page <= 1}
                onClick={() => { if (!loading && page > 1) onPageChange(page - 1); }}
              >
                {text.previous}
              </Button>
              <Button
                variant="outline"
                size="sm"
                aria-disabled={loading || page * 24 >= total}
                onClick={() => { if (!loading && page * 24 < total) onPageChange(page + 1); }}
              >
                {text.next}
              </Button>
            </div>
          </div>}
        </PageLayout>
      </SidebarInset>
    </SidebarProvider>
  );
}
