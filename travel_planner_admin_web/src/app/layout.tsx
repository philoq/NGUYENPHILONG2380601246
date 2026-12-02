import './globals.css'
export const metadata = { title: 'Travel Planner · Admin', description: 'Quản trị danh mục, kho tri thức và vận hành AI' }
export default function RootLayout({ children }: { children: React.ReactNode }) {
  return <html lang="vi"><body className="bg-bg text-text-primary min-h-screen" style={{ fontFamily: "'Quicksand', sans-serif" }}>{children}</body></html>
}
