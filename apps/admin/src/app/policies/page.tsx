import type { Metadata } from "next";
import { PoliciesView } from "@/components/policies-view";

export const metadata: Metadata = { title: "开关与版本策略" };

export default function PoliciesPage() {
  return <PoliciesView />;
}
