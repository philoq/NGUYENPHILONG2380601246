"use client";

import * as React from "react";
import { Moon, Sun } from "lucide-react";
import { useTheme } from "next-themes";

export function ThemeToggle() {
  const { theme, setTheme } = useTheme();

  return (
    <button
      onClick={() => setTheme(theme === "dark" ? "light" : "dark")}
      className="relative w-10 h-10 rounded-full bg-bg/80 hover:bg-surface flex items-center justify-center transition-all duration-300 hover:shadow-sm"
      aria-label="Toggle theme"
    >
      <Sun className="h-5 w-5 text-warning transition-all scale-100 rotate-0 dark:-rotate-90 dark:scale-0" />
      <Moon className="absolute h-5 w-5 text-primary-400 transition-all scale-0 rotate-90 dark:rotate-0 dark:scale-100" />
    </button>
  );
}
