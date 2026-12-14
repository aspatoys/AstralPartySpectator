import type { Metadata } from "next";
import { AnalyticsView } from "@/components/analytics-view";

export const metadata: Metadata = { title: "访问统计与日志" };

export default function AnalyticsPage() {
  return <AnalyticsView />;
}
