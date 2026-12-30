import { useMemo, useState } from 'react';
import { Button, Empty, Modal, Space, Table, Tabs, Tag, message } from 'antd';
import { AppstoreOutlined, FileTextOutlined, HistoryOutlined, PlusOutlined, TagsOutlined, ToolOutlined } from '@ant-design/icons';
import type { EntityType, GeoFeature, LayerDef } from '../../types';
import { newId, usePmStore, type Defect } from '../../workspace/pmStore';
import { PriorityTag, StatusTag, formatJalali, formatNumber } from '../../workspace/ui';

interface Props { open: boolean; onClose: () => void; feature: GeoFeature | null; layer?: LayerDef; type?: EntityType }

export default function AssetFileModal({ open, onClose, feature, layer, type }: Props) {
  const { defects, documents, addItem, addLog } = usePmStore();
  const [tab, setTab] = useState('gis');
  const attrs = feature?.properties?.attrs ?? {};
  const relevantDefects = useMemo(() => {
    if (!feature) return [];
    const area = feature.properties.areaCode;
    return defects.filter((d) => d.areaCode === area && (d.equipmentCode === feature.properties.businessCode || (layer?.code === 'towers' && d.domain === 'line') || (layer?.code === 'lines' && d.domain === 'line') || (layer?.code === 'substations' && d.domain === 'post') || (layer?.code === 'transformers' && d.domain === 'post'))).slice(0, 8);
  }, [defects, feature, layer]);
  const relevantDocs = documents.filter((d) => d.entityType === 'feature' || d.entityId === feature?.id || d.entityId === feature?.properties.businessCode).slice(0, 8);
  const operationsCount = relevantDefects.reduce((s, d) => s + d.operationsCount, 0);
  const goodsCount = relevantDefects.reduce((s, d) => s + d.goodsCount, 0);
  const history = relevantDefects.slice(0, 6).map((d) => ({ id: d.id, title: `${d.title} — ${d.equipmentName}`, code: d.code, status: d.status, date: d.visitDate }));

  const registerDefect = () => {
    if (!feature) return;
    const areaTitle = feature.properties.areaTitle || '';
    const item: Defect = {
      id: newId('ds'), code: `D-ID-${String(Math.floor(Math.random() * 900) + 100)}`, title: 'عیب ثبت‌شده از شناسایی تجهیز', domain: layer?.code === 'towers' || layer?.code === 'lines' ? 'line' : 'post', priority: 2,
      head: layer?.code === 'towers' || layer?.code === 'lines' ? 'عیب سازه و برج' : 'عیب تجهیزات پست', equipmentCode: feature.properties.businessCode, equipmentName: layer?.title ?? feature.properties.typeCode,
      areaCode: feature.properties.areaCode || '', areaTitle, status: 'open', visitUser: 'مدیر ارشد', serviceUser: '—', visitUnit: 'اکیپ بازدید میدانی', serviceUnit: '—', visitContractor: 'پارس نیرو', serviceContractor: '—',
      contract: 'قرارداد سرویس و نگهداری ۱۴۰۵', sourceProgram: 'ثبت شناسایی', serviceProgram: '—', visitDate: new Date().toISOString(), serviceDate: '', insertionMethod: 'وب - شناسایی تجهیز', operationsCount: 0, servicedOperationsCount: 0,
      operationsCost: 0, goodsCount: 0, goodsCost: 0, description: `عیب جدید برای تجهیز ${feature.properties.businessCode} از طریق پرونده تجهیز ثبت شد.`, lat: 35.7, lon: 51.38, featureId: feature.id,
    };
    addItem('defects', item); addLog('ثبت عیب از شناسایی تجهیز', feature.properties.businessCode); message.success('عیب جدید در پرونده تجهیز ثبت شد');
  };
  if (!feature) return null;
  return (
    <Modal open={open} onCancel={onClose} footer={null} width={820} title={<span><AppstoreOutlined /> پرونده تجهیز {feature.properties.businessCode}</span>} rootClassName="ws-modal-root asset-file-modal">
      <div className="asset-file-head"><div><span className="pm-eyebrow">{layer?.title} · {type?.title ?? feature.properties.typeCode}</span><h3>{feature.properties.businessCode}</h3><p>{feature.properties.areaTitle} · وضعیت {feature.properties.state}</p></div><Tag color="green">شناسایی معایب</Tag></div>
      <Tabs activeKey={tab} onChange={setTab} items={[
        { key: 'gis', label: 'اطلاعات فنی', icon: <AppstoreOutlined />, children: (
          <div className="pm-detail-grid asset-grid">
            <div><span>شناسه عارضه</span><strong dir="ltr">{feature.id}</strong></div><div><span>کد تجهیز</span><strong dir="ltr">{feature.properties.businessCode}</strong></div>
            <div><span>نوع</span><strong>{type?.title ?? feature.properties.typeCode}</strong></div><div><span>لایه</span><strong>{layer?.title}</strong></div>
            <div><span>امور</span><strong>{feature.properties.areaTitle}</strong></div><div><span>نسخه/بازنگری</span><strong>{feature.properties.revision ?? '—'}</strong></div>
            <div><span>هندسه</span><strong>{feature.geometry?.type ?? '—'}</strong></div><div><span>مختصات / مرکز</span><strong dir="ltr">{feature.geometry?.type === 'Point' ? (feature.geometry as any).coordinates.map((n: number) => Number(n).toFixed(5)).join(', ') : '—'}</strong></div>
            {Object.entries(attrs).map(([k, v]) => { const meta = type?.schema?.fields?.find((f) => f.key === k); return <div key={k}><span>{meta?.title ?? k}</span><strong>{meta?.enumValues?.find((e) => e.code === String(v))?.title ?? String(v ?? '—')} {meta?.unit ?? ''}</strong></div>; })}
          </div>
        ) },
        { key: 'defects', label: `معایب (${relevantDefects.length})`, icon: <TagsOutlined />, children: relevantDefects.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="عیبی برای این تجهیز ثبت نشده است"><Button type="primary" icon={<PlusOutlined />} onClick={registerDefect}>ثبت عیب جدید</Button></Empty> : (
          <div><Table<Defect> rowKey="id" size="small" pagination={false} dataSource={relevantDefects} columns={[{ title: 'کد', dataIndex: 'code', width: 100 }, { title: 'عنوان عیب', dataIndex: 'title', ellipsis: true }, { title: 'اولویت', dataIndex: 'priority', width: 80, render: (v: number) => <PriorityTag level={v} /> }, { title: 'وضعیت', dataIndex: 'status', width: 100, render: (v: string) => <StatusTag status={v} /> }, { title: 'تاریخ', dataIndex: 'visitDate', width: 105, render: (v: string) => formatJalali(v) }] as any} /><Space style={{ marginTop: 10 }}><Button type="primary" icon={<PlusOutlined />} onClick={registerDefect}>ثبت عیب جدید برای این تجهیز</Button></Space></div>
        ) },
        { key: 'docs', label: `مستندات (${relevantDocs.length})`, icon: <FileTextOutlined />, children: relevantDocs.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="مستندی برای این تجهیز ثبت نشده است" /> : relevantDocs.map((d) => <div key={d.id} className="pm-doc-row"><FileTextOutlined /><div><strong>{d.title}</strong><small dir="ltr">{d.fileName} · {d.size}</small></div><span>{formatJalali(d.date)}</span></div>) },
        { key: 'ops', label: 'عملیات و کالا', icon: <ToolOutlined />, children: (
          <div className="asset-ops-grid"><div><span>تعداد کل عملیات ثبت‌شده</span><strong>{formatNumber(operationsCount)}</strong></div><div><span>تعداد اقلام کالا</span><strong>{formatNumber(goodsCount)}</strong></div><div><span>هزینه برآوردی (ریال)</span><strong dir="ltr">{formatNumber(relevantDefects.reduce((s, d) => s + d.operationsCost + d.goodsCost, 0))}</strong></div><div><span>معایب بحرانی</span><strong>{formatNumber(relevantDefects.filter((d) => d.priority === 1).length)}</strong></div></div>
        ) },
        { key: 'history', label: 'تاریخچه', icon: <HistoryOutlined />, children: history.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="تاریخچه‌ای موجود نیست" /> : history.map((h) => <div key={h.id} className="asset-history-row"><span className="asset-history-dot" /><div><strong>{h.title}</strong><small>{h.code} · {formatJalali(h.date)}</small></div><StatusTag status={h.status} /></div>) },
      ]} />
    </Modal>
  );
}
