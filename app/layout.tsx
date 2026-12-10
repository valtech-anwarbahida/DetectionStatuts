import type { Metadata } from "next";
import type { ReactNode } from "react";
import "bootstrap/dist/css/bootstrap.min.css";
import "bootstrap-icons/font/bootstrap-icons.css";
import "./globals.css";
import Navbar from "@/components/Navbar";

export const metadata: Metadata = {
  title: "DetectionStatuts — Tampon de commune (مقاطعة)",
  description:
    "Extraction automatique de la date du tampon de la commune sur la dernière page d'un PDF.",
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="fr">
      <body>
        <Navbar />
        <main className="container py-4">{children}</main>
        <footer className="border-top mt-auto">
          <div className="container py-3 small text-muted d-flex flex-wrap gap-2 justify-content-between">
            <span>DetectionStatuts — usage local, sans comptes.</span>
            <span>
              Analyse limitée à la <strong>dernière page</strong> · aucune date inventée.
            </span>
          </div>
        </footer>
      </body>
    </html>
  );
}
