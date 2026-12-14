import type { Metadata } from "next";
import { ApiDocsView } from "@/components/api-docs-view";

export const metadata: Metadata = {
  title: "API 文档",
  description: "吉星派对观战查手牌 HTTP API 文档与调用示例。",
};

export default function DocsPage() {
  return <ApiDocsView />;
}
