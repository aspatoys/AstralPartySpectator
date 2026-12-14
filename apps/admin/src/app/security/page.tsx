import type { Metadata } from "next";
import { SecurityView } from "@/components/security-view";

export const metadata: Metadata = { title: "安全与连接模式" };

export default function SecurityPage() {
  return <SecurityView />;
}
