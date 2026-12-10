"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useState } from "react";

const LINKS = [
  { href: "/dashboard", label: "Tableau de bord", icon: "bi-speedometer2" },
  { href: "/documents", label: "Documents", icon: "bi-folder2-open" },
  { href: "/upload", label: "Importer", icon: "bi-cloud-arrow-up" },
  { href: "/results", label: "Résultats", icon: "bi-calendar-check" },
];

export default function Navbar() {
  const pathname = usePathname();
  const [open, setOpen] = useState(false);

  return (
    <nav className="navbar navbar-expand-lg navbar-dark bg-primary shadow-sm">
      <div className="container">
        <Link className="navbar-brand fw-bold" href="/dashboard">
          <i className="bi bi-stamp me-2" aria-hidden="true" />
          DetectionStatuts
          <span className="d-none d-md-inline fw-normal small ms-2 opacity-75">
            Tampon de commune
          </span>
        </Link>
        <button
          className="navbar-toggler"
          type="button"
          aria-expanded={open}
          aria-label="Basculer la navigation"
          onClick={() => setOpen((v) => !v)}
        >
          <span className="navbar-toggler-icon" />
        </button>
        <div className={`collapse navbar-collapse ${open ? "show" : ""}`}>
          <ul className="navbar-nav ms-auto gap-1">
            {LINKS.map((link) => {
              const active = pathname === link.href || pathname.startsWith(`${link.href}/`);
              return (
                <li className="nav-item" key={link.href}>
                  <Link
                    className={`nav-link ${active ? "active fw-semibold" : ""}`}
                    href={link.href}
                    aria-current={active ? "page" : undefined}
                    onClick={() => setOpen(false)}
                  >
                    <i className={`bi ${link.icon} me-1`} aria-hidden="true" />
                    {link.label}
                  </Link>
                </li>
              );
            })}
          </ul>
        </div>
      </div>
    </nav>
  );
}
