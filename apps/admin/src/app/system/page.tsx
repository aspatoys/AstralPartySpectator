import type { Metadata } from "next";
import { SystemView } from "@/components/system-view";

export const metadata: Metadata = { title: "系统诊断" };

export default function SystemPage() {
  return <SystemView />;
}
