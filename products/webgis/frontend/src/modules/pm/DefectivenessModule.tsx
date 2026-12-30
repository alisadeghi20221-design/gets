import { useMemo, useState } from 'react';
import { Button, Card, Empty, Progress, Segmented, Select, Table, Tag } from 'antd';
import { FileSearchOutlined, WarningOutlined } from '@ant-design/icons';
import { AREAS, usePmStore } from '../../workspace/pmStore';
import { Kpi, PriorityTag, StatusTag, downloadCsv, formatNumber } from '../../workspace/ui';

export default function DefectivenessModule() {
  const { defects } = usePmStore();
  const [domain, setDomain] = useState<'all' | 'line' | 'post'>('all'); const [area, setArea] = useState<string>();
  const list = useMemo(() => defects.filter((d) => (domain === 'all' || d.domain === domain) && (!area || d.areaCode === area)), [defects, domain, area]);
  const byHead = useMemo(() => { const map = new Map<string, { head: string; total: number; open: number; critical: number; cost: number }>(); list.forEach((d) => { const e = map.get(d.head) ?? { head: d.head, total: 0, open: 0, critical: 0, cost: 0 }; e.total++; if (['open', 'in_service'].includes(d.status)) e.open++; if (d.priority === 1) e.critical++; e.cost += d.operationsCost + d.goodsCost; map.set(d.head, e); }); return [...map.values()].sort((a, b) => b.total - a.total); }, [list]);
  const byArea = AREAS.map((a) => ({ area: a.title, code: a.code, total: list.filter((d) => d.areaCode === a.code).length, open: list.filter((d) => d.areaCode === a.code && ['open', 'in_service'].includes(d.status)).length, serviced: list.filter((d) => d.areaCode === a.code && ['serviced', 'closed'].includes(d.status)).length }));
  const totalCost = list.reduce((s, d) => s + d.operationsCost + d.goodsCost, 0);
  const maxHead = Math.max(1, ...byHead.map((h) => h.total));
  return (
    <div className="pm-module">
      <div className="pm-kpis">
        <Kpi label="کل نواقص" value={list.length} hint={`${byHead.length} سرشاخه عیب`} tone="ink" icon={<FileSearchOutlined />} />
        <Kpi label="نواقص باز" value={list.filter((d) => ['open', 'in_service'].includes(d.status)).length} tone="coral" icon={<WarningOutlined />} />
        <Kpi label="اولویت بحرانی" value={list.filter((d) => d.priority === 1).length} tone="amber" />
        <Kpi label="هزینه برآوردی (میلیون ریال)" value={formatNumber(Math.round(totalCost / 1_000_000))} tone="teal" />
      </div>
      <div className="pm-toolbar"><Segmented value={domain} onChange={(v) => setDomain(v as any)} options={[{ value: 'all', label: 'همه نواقص' }, { value: 'line', label: 'نواقص خطوط' }, { value: 'post', label: 'نواقص پست' }]} /><Select allowClear placeholder="همه امور" value={area} onChange={setArea} options={AREAS.map((a) => ({ value: a.code, label: a.title }))} style={{ width: 170 }} /><span className="pm-toolbar-spacer" /><Button onClick={() => downloadCsv('defectiveness.csv', [{ title: 'سرشاخه', value: (r) => r.head }, { title: 'تعداد', value: (r) => r.total }, { title: 'باز', value: (r) => r.open }, { title: 'بحرانی', value: (r) => r.critical }], byHead)}>خروجی CSV</Button></div>
      <div className="defectiveness-layout">
        <Card size="small" title="پراکندگی نواقص بر اساس سرشاخه عیب" className="defect-bars-card"><div className="defect-bars">{byHead.map((h) => <div key={h.head} className="defect-bar-row"><div className="defect-bar-head"><strong>{h.head}</strong><span>{formatNumber(h.total)} مورد · {formatNumber(h.open)} باز</span></div><Progress percent={Math.round((h.total / maxHead) * 100)} showInfo={false} strokeColor={h.critical > 1 ? '#d97706' : '#0f766e'} /><div className="defect-bar-foot"><span>بحرانی: {formatNumber(h.critical)}</span><span>هزینه: {formatNumber(Math.round(h.cost / 1_000_000))} م.ر</span></div></div>)}</div></Card>
        <Card size="small" title="وضعیت نواقص به تفکیک امور"><Table rowKey="code" size="small" dataSource={byArea} pagination={false} columns={[{ title: 'امور', dataIndex: 'area', ellipsis: true }, { title: 'کل', dataIndex: 'total', width: 55, align: 'center' }, { title: 'باز', dataIndex: 'open', width: 55, align: 'center', render: (v: number) => <Tag color={v ? 'red' : 'green'}>{formatNumber(v)}</Tag> }, { title: 'سرویس‌شده', dataIndex: 'serviced', width: 85, align: 'center' }] as any} /><div className="pm-section-head"><h4>نواقص با اولویت بحرانی</h4></div>{list.filter((d) => d.priority === 1).slice(0, 6).map((d) => <div key={d.id} className="critical-defect-row"><PriorityTag level={d.priority} /><div className="pm-two-line"><strong>{d.title}</strong><small>{d.equipmentName} · {d.areaTitle}</small></div><StatusTag status={d.status} /></div>)}</Card>
      </div>
    </div>
  );
}
