import AppLayout from '@/components/layout/AppLayout'
import KnowledgeGraphPanel from '@/components/catalog/KnowledgeGraphPanel'

export default function KnowledgePage() {
  return (
    <AppLayout>
      <main className="mx-auto max-w-5xl space-y-5 px-4 py-8 sm:px-6">
        <h1 className="font-display text-2xl font-bold sm:text-3xl">Kho tri thức</h1>
        <KnowledgeGraphPanel />
      </main>
    </AppLayout>
  )
}
