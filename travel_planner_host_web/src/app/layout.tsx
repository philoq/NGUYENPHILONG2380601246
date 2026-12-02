import "@/app/globals.css";
import { Toaster } from "react-hot-toast";
import { ThemeProvider } from "@/components/ThemeProvider";
import OnboardingTour from "@/components/onboarding/OnboardingTour";

export const metadata = {
  title: 'Travel Planner - Host Portal',
  description: 'Hệ thống Lịch trình Du lịch Thông minh dành cho Chủ Nhà',
  icons: {
    icon: '/logo.png',
  },
}

export default function RootLayout({
  children,
}: {
  children: React.ReactNode
}) {
  return (
    <html lang="vi" suppressHydrationWarning>
      <head>
        <script dangerouslySetInnerHTML={{ __html: `
          try {
            var f = localStorage.getItem('appFont') || 'inter';
            document.documentElement.setAttribute('data-font', f);
          } catch(e) {}
        `}} />
      </head>
      <body className="bg-bg text-text-primary min-h-screen">
        <ThemeProvider attribute="class" defaultTheme="system" enableSystem disableTransitionOnChange>
          <Toaster position="top-right" />
          <OnboardingTour />
          {children}
        </ThemeProvider>
      </body>
    </html>
  )
}
