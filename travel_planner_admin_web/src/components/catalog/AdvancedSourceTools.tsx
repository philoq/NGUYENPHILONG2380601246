'use client'

import { useState } from 'react'
import AddressSourceDiscoveryPanel from './AddressSourceDiscoveryPanel'
import KnowledgeQualityPanel from './KnowledgeQualityPanel'
import KnowledgeSupplementPanel from './KnowledgeSupplementPanel'
import KnowledgeUpdatesPanel from './KnowledgeUpdatesPanel'

const tools = [
  { id: 'batch', label: 'Đối chiếu theo lô', Panel: KnowledgeQualityPanel },
  { id: 'address', label: 'Tìm bằng chứng địa chỉ', Panel: AddressSourceDiscoveryPanel },
  { id: 'map', label: 'Kiểm tra trên OpenStreetMap', Panel: KnowledgeSupplementPanel },
  { id: 'updates', label: 'Xem thay đổi từ Wikidata', Panel: KnowledgeUpdatesPanel },
] as const
type ToolId = typeof tools[number]['id']

export default function AdvancedSourceTools() {
  const [selected, setSelected] = useState<ToolId | ''>('')
  const [opened, setOpened] = useState<ToolId[]>([])

  function selectTool(value: string) {
    const tool = tools.find(item => item.id === value)
    setSelected(tool?.id ?? '')
    if (tool) setOpened(current => current.includes(tool.id) ? current : [...current, tool.id])
  }

  return <div className="space-y-3">
    <label className="label block max-w-sm">
      Việc cần làm
      <select className="input mt-1 w-full" value={selected} onChange={event => selectTool(event.target.value)}>
        <option value="">Chọn một công việc</option>
        {tools.map(tool => <option key={tool.id} value={tool.id}>{tool.label}</option>)}
      </select>
    </label>
    {tools.filter(tool => opened.includes(tool.id)).map(({ id, Panel }) => (
      <div key={id} hidden={selected !== id}><Panel /></div>
    ))}
  </div>
}
