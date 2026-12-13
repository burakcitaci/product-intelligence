import { Badge, type StatusTone } from "@/components/ui/badge";

const tones = {
  "In review": "warning",
  Approved: "success",
  Rejected: "critical",
  Published: "success",
  Unknown: "unknown",
} satisfies Record<string, StatusTone>;

type StatusLabel = keyof typeof tones;

export function draftStatusLabel(status: number | string): StatusLabel {
  switch (String(status).trim().toLowerCase()) {
    case "0":
    case "pending review":
    case "pendingreview":
      return "In review";
    case "1":
    case "approved":
      return "Approved";
    case "2":
    case "rejected":
      return "Rejected";
    default:
      return "Unknown";
  }
}

export function StatusBadge({ status }: { status: StatusLabel }) {
  return <Badge tone={tones[status]}>{status}</Badge>;
}
