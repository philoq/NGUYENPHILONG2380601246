import AppLayout from '@/components/layout/AppLayout'
import CatalogWorkspace from '@/components/catalog/CatalogWorkspace'

export default function Page() {
  return <AppLayout><main className="mx-auto max-w-5xl space-y-6 px-4 py-8">
    <h1 className="font-display text-2xl font-bold">Duyệt địa điểm</h1>
    <CatalogWorkspace mode="review" />
  </main></AppLayout>
}
