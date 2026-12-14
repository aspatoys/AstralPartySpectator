import type { Metadata } from "next";
import { AccountsView } from "@/components/accounts-view";

export const metadata: Metadata = { title: "官方账号池" };

export default function AccountsPage() {
  return <AccountsView />;
}
