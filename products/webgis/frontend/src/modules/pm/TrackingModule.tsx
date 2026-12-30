import { useMemo, useState } from 'react';
import { Button, Card, Empty, InputNumber, Select, Space, Table, Tag, message } from 'antd';
import { AimOutlined, ClearOutlined, EyeOutlined, FieldTimeOutlined } from '@ant-design/icons';
import { USERS, usePmStore, type TrackRecord } from '../../workspace/pmStore';
import { Kpi, formatJalali, formatNumber } from '../../workspace/ui';
import { sendMapCommand } from '../../workspace/mapBus';

const TYPE_LABEL: Record<string, string> = { visit: 'برنامه بازدید', service: 'برنامه سرویس' };

export default function TrackingModule() {
  const { tracks, addLog } = usePmStore();
  const [user, setUser] = useState<string>(); const [programId, setProgramId] = useState<string>(); const [type, setType] = useState<string>(); const [accuracy, setAccuracy] = useState<number>(20);
  const [from, setFrom] = useState(''); const [to, setTo] = useState('');
  const [selectedId, setSelectedId] = useState<string | null>(tracks[0]?.id ?? null);
  const [onMapId, setOnMapId] = useState<string | null>(null);
  const list = useMemo(() => tracks.filter((t) => {
    if (user && t.user !== user) return false; if (programId && t.programId !== programId) return false; if (type && t.programType !== type) return false;
    if (from && t.startDate.slice(0, 10) < from) return false; if (to && t.startDate.slice(0, 10) > to) return false;
    return t.points.some((p) => p.accuracy <= accuracy);
  }), [tracks, user, programId, type, accuracy, from, to]);
  const selected = tracks.find((t) => t.id === selectedId) ?? list[0] ?? null;
  const show = (track: TrackRecord) => {
    sendMapCommand({ type: 'draw-track', points: track.points.map((p) => ({ lon: p.lon, lat: p.lat, time: p.time, speed: p.speed })), color: '#0f766e' });
    setOnMapId(track.id); addLog('نمایش مسیر کاربر روی نقشه', track.programName); message.success(`مسیر ${track.user} روی نقشه نمایش داده شد`);
  };
  const pts = selected?.points ?? [];
  const bounds = pts.reduce((a, p) => ({ minLon: Math.min(a.minLon, p.lon), maxLon: Math.max(a.maxLon, p.lon), minLat: Math.min(a.minLat, p.lat), maxLat: Math.max(a.maxLat, p.lat) }), { minLon: 51.2, maxLon: 51.6, minLat: 35.5, maxLat: 35.95 });
  const path = pts.map((p, i) => `${20 + ((p.lon - bounds.minLon) / Math.max(0.02, bounds.maxLon - bounds.minLon || 0.3)) * 590},${150 - ((p.lat - bounds.minLat) / Math.max(0.02, bounds.maxLat - bounds.minLat || 0.3)) * 120}`).join(' ');
  const avgSpeed = pts.length ? pts.reduce((s, p) => s + p.speed, 0) / pts.length : 0;

  return (
    <div className="pm-module">
      <div className="pm-kpis">
        <Kpi label="مسیرهای ثبت‌شده" value={tracks.length} hint="ردیابی میدانی اکیپ‌ها" tone="ink" icon={<AimOutlined />} />
        <Kpi label="مسیرهای مطابق فیلتر" value={list.length} tone="teal" />
        <Kpi label="نقاط مسیر انتخابی" value={pts.length} hint={`میانگین سرعت ${formatNumber(avgSpeed, 1)} km/h`} tone="amber" icon={<FieldTimeOutlined />} />
        <Kpi label="حداکثر خطای مجاز" value={`${formatNumber(accuracy)} متر`} tone="coral" />
      </div>
      <Card size="small" className="pm-filter-card" title="فیلترهای ردیابی">
        <div className="pm-filter-grid">
          <label>کاربر<Select allowClear showSearch placeholder="همه کاربران" value={user} onChange={setUser} options={[...new Set(tracks.map((t) => t.user))].map((u) => ({ value: u, label: u }))} style={{ width: '100%' }} /></label>
          <label>نام برنامه<Select allowClear showSearch placeholder="همه برنامه‌ها" value={programId} onChange={setProgramId} options={tracks.map((t) => ({ value: t.programId, label: t.programName }))} style={{ width: '100%' }} /></label>
          <label>نوع برنامه<Select allowClear placeholder="همه" value={type} onChange={setType} options={[{ value: 'visit', label: 'برنامه بازدید' }, { value: 'service', label: 'برنامه سرویس' }]} style={{ width: '100%' }} /></label>
          <label>حداکثر دقت ثبت نقاط (متر)<InputNumber min={1} max={100} value={accuracy} onChange={(v) => setAccuracy(Number(v ?? 20))} style={{ width: '100%' }} /></label>
          <label>از تاریخ<input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></label>
          <label>تا تاریخ<input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></label>
        </div>
      </Card>
      <div className="tracking-layout">
        <div className="pm-table-wrap tracking-table">
          <Table<TrackRecord> rowKey="id" size="middle" dataSource={list} pagination={false} scroll={{ y: 300 }} locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="مسیری با این فیلترها یافت نشد" /> }} onRow={(r) => ({ onClick: () => setSelectedId(r.id) })}
            rowClassName={(r) => r.id === selected?.id ? 'pm-row-selected' : ''}
            columns={[
              { title: 'کاربر', dataIndex: 'user', width: 135, ellipsis: true }, { title: 'اکیپ / پیمانکار', width: 160, render: (_: any, r: any) => <div className="pm-two-line"><strong>{r.unit}</strong><small>{r.contractor}</small></div> },
              { title: 'برنامه', dataIndex: 'programName', width: 210, ellipsis: true, render: (v: string, r: any) => <div className="pm-two-line"><strong>{v}</strong><small>{TYPE_LABEL[r.programType]} · {formatJalali(r.startDate)}</small></div> },
              { title: 'نقاط', dataIndex: 'points', width: 70, align: 'center', render: (p: any[]) => <Tag color="cyan">{p.length}</Tag> },
              { title: '', width: 92, render: (_: any, r: any) => <Button size="small" type="primary" ghost icon={<EyeOutlined />} onClick={(e) => { e.stopPropagation(); show(r); }}>نمایش</Button> },
            ] as any}
          />
        </div>
        <Card size="small" className="tracking-map-card" title={selected ? `مسیر ${selected.user}` : 'مسیر روی نقشه'}
          extra={onMapId ? <Button size="small" icon={<ClearOutlined />} onClick={() => { sendMapCommand({ type: 'clear-temp' }); setOnMapId(null); }}>پاک کردن از نقشه</Button> : null}>
          {selected ? (
            <div className="tracking-preview">
              <svg viewBox="0 0 630 165" className="pm-spatial-svg" role="img" aria-label="پیش‌نمایش مسیر">
                <defs><pattern id="trkgrid" width="30" height="30" patternUnits="userSpaceOnUse"><path d="M30 0H0V30" fill="none" stroke="#dbe9e4" strokeWidth="0.7" /></pattern></defs>
                <rect width="630" height="165" fill="#f5faf8" /><rect width="630" height="165" fill="url(#trkgrid)" />
                <polyline points={path} fill="none" stroke="#0f766e" strokeWidth="3" strokeLinecap="round" strokeLinejoin="round" strokeDasharray="8 4" />
                {pts.map((p, i) => { const x = 20 + ((p.lon - bounds.minLon) / Math.max(0.02, bounds.maxLon - bounds.minLon || 0.3)) * 590; const y = 150 - ((p.lat - bounds.minLat) / Math.max(0.02, bounds.maxLat - bounds.minLat || 0.3)) * 120; return <g key={i}><circle cx={x} cy={y} r={i === 0 || i === pts.length - 1 ? 5 : 3.2} fill={i === 0 ? '#d97706' : i === pts.length - 1 ? '#dc2626' : '#0f766e'} stroke="#fff" strokeWidth="1.2"><title>{`${p.time} · ${p.speed} km/h · دقت ${p.accuracy} متر`}</title></circle></g>; })}
                <text x="10" y="16" className="pm-map-caption">شروع (نارنجی) ← پایان (قرمز) · {pts.length} نقطه</text>
              </svg>
              <div className="pm-detail-grid">
                <div><span>اکیپ</span><strong>{selected.unit}</strong></div><div><span>پیمانکار</span><strong>{selected.contractor}</strong></div>
                <div><span>نوع برنامه</span><strong>{TYPE_LABEL[selected.programType]}</strong></div><div><span>تاریخ</span><strong>{formatJalali(selected.startDate)}</strong></div>
                <div><span>حداکثر سرعت</span><strong>{formatNumber(Math.max(...pts.map((p) => p.speed)), 1)} km/h</strong></div><div><span>میانگین دقت</span><strong>{formatNumber(pts.reduce((s, p) => s + p.accuracy, 0) / Math.max(1, pts.length), 1)} متر</strong></div>
              </div>
              <Space wrap><Button type="primary" icon={<AimOutlined />} onClick={() => show(selected)}>نمایش مسیر روی نقشه اصلی</Button><Button icon={<EyeOutlined />} onClick={() => message.info(`${pts.length} نقطه در بازه ${formatJalali(selected.startDate)} ثبت شده است`)}>جزئیات نقاط</Button></Space>
            </div>
          ) : <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="مسیری انتخاب نشده است" />}
        </Card>
      </div>
    </div>
  );
}
