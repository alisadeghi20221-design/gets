import { useEffect, useMemo, useState } from 'react';
import { Alert, Button, Card, Empty, Input, Segmented, Select, Space, Table, Tag, message } from 'antd';
import { BookOutlined, FilterOutlined, PrinterOutlined, SaveOutlined, SearchOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../api';
import type { Catalog, ReportColumn, ReportDefinition, ReportResult } from '../types';
import { apiErrorMessage, formatDateTime, showApiError } from '../utils';
import { DEFAULT_MONITORING } from '../map/clientLogic';
import type { MonitoringData } from '../map/clientTypes';

type SavedReport = { id: string; title: string; reportId: string; params?: Record<string, any>; savedAtUtc: string };
type ResultTable = { title: string; columns: { key: string; title: string }[]; rows: Record<string, any>[]; generatedAtUtc: string };

const MONITOR_REPORTS = [
  { id: 'mon:defects', category: 'monitoring', titleKey: 'reports.defects' },
  { id: 'mon:incidents', category: 'monitoring', titleKey: 'reports.incidents' },
  { id: 'mon:visits', category: 'monitoring', titleKey: 'reports.visits' },
];

function readMonitoring(): MonitoringData {
  try {
    const raw = localStorage.getItem('webgis.monitoring');
    if (raw) {
      const saved = JSON.parse(raw) as Partial<MonitoringData>;
      return {
        defects: Array.isArray(saved.defects) ? saved.defects : DEFAULT_MONITORING.defects,
        visitBases: Array.isArray(saved.visitBases) ? saved.visitBases : DEFAULT_MONITORING.visitBases,
        incidents: Array.isArray(saved.incidents) ? saved.incidents : DEFAULT_MONITORING.incidents,
        gpsRoute: Array.isArray(saved.gpsRoute) ? saved.gpsRoute : DEFAULT_MONITORING.gpsRoute,
        visitPolygon: saved.visitPolygon ?? null,
      };
    }
  } catch { /* ignore corrupt local storage */ }
  return DEFAULT_MONITORING;
}

export default function ReportsPage() {
  const { t, i18n } = useTranslation();
  const language = i18n.language === 'en' ? 'en' : 'fa';
  const reportsQuery = useQuery({ queryKey: ['reports'], queryFn: () => api<{ items: ReportDefinition[] }>('/api/v1/reports') });
  const catalogQuery = useQuery({ queryKey: ['catalog'], queryFn: () => api<Catalog>('/api/v1/catalog') });
  const apiReports = reportsQuery.data?.items ?? [];
  const entityTypes = catalogQuery.data?.entityTypes ?? [];

  const [filter, setFilter] = useState('');
  const [selectedId, setSelectedId] = useState<string>('api:overall');
  const [savedReports, setSavedReports] = useState<SavedReport[]>(() => { try { const raw = localStorage.getItem('webgis.myReports'); return raw ? JSON.parse(raw) as SavedReport[] : []; } catch { return []; } });
  const [entityTypeCodes, setEntityTypeCodes] = useState<string[]>([]);
  const [entityTypeCode, setEntityTypeCode] = useState<string | undefined>();
  const [fieldKey, setFieldKey] = useState<string | undefined>();
  const [values, setValues] = useState<string[]>([]);
  const [running, setRunning] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<ResultTable | null>(null);

  useEffect(() => { try { localStorage.setItem('webgis.myReports', JSON.stringify(savedReports)); } catch { /* ignore */ } }, [savedReports]);
  useEffect(() => {
    if (!reportsQuery.isSuccess) return;
    if (apiReports.length > 0 && !apiReports.some((r) => `api:${r.code}` === selectedId)) {
      if (!selectedId.startsWith('mon:') && !selectedId.startsWith('saved:')) setSelectedId(`api:${apiReports[0].code}`);
    }
  }, [reportsQuery.isSuccess, reportsQuery.data, selectedId]);

  const selectedSaved = selectedId.startsWith('saved:') ? savedReports.find((r) => `saved:${r.id}` === selectedId) : undefined;
  const activeId = selectedSaved?.reportId ?? selectedId;
  const activeApiReport = activeId.startsWith('api:') ? apiReports.find((r) => `api:${r.code}` === activeId) : undefined;
  const activeMonitor = activeId.startsWith('mon:') ? MONITOR_REPORTS.find((r) => r.id === activeId) : undefined;
  const activeTitle = activeApiReport?.title ?? (activeMonitor ? t(activeMonitor.titleKey) : selectedSaved?.title ?? '');
  const activeCategory = activeId.startsWith('api:') ? 'official' : activeId.startsWith('mon:') ? 'monitoring' : '';
  const isLayer = activeApiReport?.code.toLowerCase() === 'layer';
  const isOverall = activeApiReport?.code.toLowerCase() === 'overall';
  const selectedType = entityTypes.find((type) => type.code === entityTypeCode);
  const fields = selectedType?.schema?.fields ?? [];
  const selectedField = fields.find((field) => field.key === fieldKey);
  const valueOptions = useMemo(() => (selectedField?.enumValues ?? []).map((v) => ({ value: v.code, label: `${v.title} (${v.code})` })), [selectedField]);

  const run = async () => {
    setError(null);
    if (activeMonitor) {
      const data = readMonitoring();
      let columns: { key: string; title: string }[]; let rows: Record<string, any>[];
      if (activeMonitor.id === 'mon:defects') {
        columns = [{ key: 'code', title: t('common.code') }, { key: 'title', title: t('common.title') }, { key: 'severity', title: t('map.monitor.severity') }, { key: 'status', title: t('common.status') }, { key: 'area', title: t('common.area') }, { key: 'reportedAtUtc', title: t('map.monitor.reported') }];
        rows = data.defects.map((d) => ({ id: d.id, code: d.code, title: language === 'en' ? d.titleEn : d.title, severity: t(`map.monitor.${d.severity}`), status: t(`map.monitor.${d.status}`), area: d.area, reportedAtUtc: formatDateTime(d.reportedAtUtc, language) }));
      } else if (activeMonitor.id === 'mon:incidents') {
        columns = [{ key: 'code', title: t('common.code') }, { key: 'title', title: t('common.title') }, { key: 'type', title: t('common.type') }, { key: 'severity', title: t('map.monitor.severity') }, { key: 'status', title: t('common.status') }, { key: 'occurredAtUtc', title: t('common.date') }];
        rows = data.incidents.map((i) => ({ id: i.id, code: i.code, title: language === 'en' ? i.titleEn : i.title, type: i.type, severity: t(`map.monitor.${i.severity}`), status: t(`map.monitor.${i.status}`), occurredAtUtc: formatDateTime(i.occurredAtUtc, language) }));
      } else {
        columns = [{ key: 'title', title: t('map.monitor.visitBases') }, { key: 'team', title: t('map.monitor.team') }, { key: 'progress', title: t('map.monitor.progress') }, { key: 'visits', title: t('map.monitor.visits') }];
        rows = data.visitBases.map((b) => ({ id: b.id, title: language === 'en' ? b.titleEn : b.title, team: b.team, progress: `${b.progress}%`, visits: `${b.completedVisits} / ${b.plannedVisits}` }));
      }
      setResult({ title: activeTitle, columns, rows, generatedAtUtc: new Date().toISOString() });
      return;
    }
    if (!activeApiReport) { message.warning(t('reports.noMatch')); return; }
    if (isLayer && (!entityTypeCode || !fieldKey)) { message.warning(language === 'en' ? 'Choose asset type and field first.' : 'ابتدا نوع عارضه و فیلد را انتخاب کنید'); return; }
    const parameters = isLayer ? { entityTypeCode, fieldKey, ...(values.length > 0 ? { values } : {}) } : isOverall ? (entityTypeCodes.length > 0 ? { entityTypeCodes } : {}) : {};
    setRunning(true);
    try {
      const data = await api<ReportResult>(`/api/v1/reports/${encodeURIComponent(activeApiReport.code)}/execute`, { method: 'POST', body: { parameters } });
      setResult({ title: data.title ?? activeApiReport.title, columns: (data.columns ?? []) as ReportColumn[], rows: data.rows ?? [], generatedAtUtc: data.generatedAtUtc ?? new Date().toISOString() });
    } catch (err) { showApiError(err); setError(apiErrorMessage(err, t('common.result'))); setResult(null); } finally { setRunning(false); }
  };

  const selectItem = (id: string) => {
    setSelectedId(id); setResult(null); setError(null);
    const saved = id.startsWith('saved:') ? savedReports.find((r) => `saved:${r.id}` === id) : undefined;
    setEntityTypeCodes(saved?.params?.entityTypeCodes ?? []); setEntityTypeCode(saved?.params?.entityTypeCode); setFieldKey(saved?.params?.fieldKey); setValues(saved?.params?.values ?? []);
  };
  const saveToMine = () => {
    if (!activeId) return;
    const params = isLayer ? { entityTypeCode, fieldKey, values } : isOverall ? { entityTypeCodes } : {};
    const existing = savedReports.find((r) => r.reportId === activeId && JSON.stringify(r.params ?? {}) === JSON.stringify(params));
    if (existing) { message.info(t('reports.saved')); return; }
    const entry: SavedReport = { id: `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`, title: activeTitle, reportId: activeId, params, savedAtUtc: new Date().toISOString() };
    setSavedReports((prev) => [...prev, entry]); message.success(t('reports.saved'));
  };
  const removeSaved = (id: string) => {
    setSavedReports((prev) => prev.filter((r) => r.id !== id));
    if (selectedId === `saved:${id}`) setSelectedId(apiReports[0] ? `api:${apiReports[0].code}` : 'mon:defects');
    message.success(t('reports.removed'));
  };

  const query = filter.trim().toLowerCase();
  const match = (text: string) => !query || text.toLowerCase().includes(query);
  const treeSections = [
    { key: 'official', label: t('reports.categories.official'), items: apiReports.map((r) => ({ id: `api:${r.code}`, title: r.title, description: r.description })) },
    { key: 'monitoring', label: t('reports.categories.monitoring'), items: MONITOR_REPORTS.map((r) => ({ id: r.id, title: t(r.titleKey), description: '' })) },
    { key: 'mine', label: t('reports.myReports'), items: savedReports.map((r) => ({ id: `saved:${r.id}`, title: r.title, description: formatDateTime(r.savedAtUtc, language, false), saved: true })) },
  ].map((section) => ({ ...section, items: section.items.filter((item) => match(`${item.title} ${item.description}`)) }));
  const tableColumns = (result?.columns ?? []).map((col) => ({ title: col.title || col.key, dataIndex: col.key, key: col.key }));
  const reportParams = activeApiReport && isOverall ? { entityTypeCodes } : isLayer ? { entityTypeCode, fieldKey, values } : {};

  return (
    <div className="page-wrap reports-page">
      <header className="page-head no-print">
        <div>
          <span className="eyebrow">WebGIS · {t('nav.reports')}</span>
          <h1 className="page-title">{t('reports.title')}</h1>
          <p className="page-sub">{t('reports.subtitle')}</p>
        </div>
      </header>

      <div className="reports-layout">
        <aside className="reports-tree page-card no-print" aria-label={t('reports.treeTitle')}>
          <div className="reports-tree-head"><BookOutlined /><strong>{t('reports.treeTitle')}</strong></div>
          <Input allowClear prefix={<SearchOutlined />} value={filter} onChange={(e) => setFilter(e.target.value)} placeholder={t('reports.filterPlaceholder')} aria-label={t('reports.filterPlaceholder')} />
          {treeSections.map((section) => (
            <div className="report-tree-section" key={section.key}>
              <div className="report-tree-title">{section.label}<Tag>{section.items.length}</Tag></div>
              {section.items.length === 0 ? <div className="panel-note">{section.key === 'mine' ? t('reports.noSaved') : t('reports.noMatch')}</div> : section.items.map((item) => (
                <div key={item.id} className={`report-tree-item${selectedId === item.id ? ' active' : ''}`}>
                  <button type="button" onClick={() => selectItem(item.id)}>
                    <span>{item.title}</span>{item.description ? <small>{item.description}</small> : null}
                  </button>
                  {'saved' in item && item.saved ? <Button type="text" size="small" danger aria-label={t('reports.remove')} onClick={() => removeSaved(item.id.replace('saved:', ''))}>×</Button> : null}
                </div>
              ))}
            </div>
          ))}
        </aside>

        <section className="reports-workspace page-card">
          {selectedId.startsWith('saved:') && !selectedSaved ? <Empty description={t('reports.noMatch')} /> : (
            <>
              <div className="reports-work-head no-print">
                <div>
                  <Tag color={activeCategory === 'official' ? 'cyan' : activeCategory === 'monitoring' ? 'orange' : 'purple'}>{activeCategory === 'official' ? t('reports.categories.official') : activeCategory === 'monitoring' ? t('reports.categories.monitoring') : t('reports.myReports')}</Tag>
                  <h2>{activeTitle || t('reports.desc')}</h2>
                  <p>{activeApiReport?.description || (activeMonitor ? t('reports.subtitle') : t('reports.desc'))}</p>
                </div>
                <Space wrap>
                  <Button type="primary" icon={<FilterOutlined />} loading={running} onClick={() => { void run(); }}>{t('reports.run')}</Button>
                  <Button icon={<PrinterOutlined />} disabled={!result} onClick={() => window.print()}>{t('reports.print')}</Button>
                  <Button icon={<SaveOutlined />} onClick={saveToMine}>{t('reports.saveToMine')}</Button>
                </Space>
              </div>

              {activeApiReport ? (
                <div className="report-params no-print">
                  {isLayer ? (
                    <div className="report-param-grid">
                      <label>{t('common.type')}<Select showSearch optionFilterProp="label" value={entityTypeCode} placeholder={t('common.choose')} options={entityTypes.map((type) => ({ value: type.code, label: type.title }))} onChange={(v) => { setEntityTypeCode(v); setFieldKey(undefined); setValues([]); }} /></label>
                      <label>{t('common.field')}<Select value={fieldKey} disabled={!entityTypeCode} placeholder={t('common.choose')} options={fields.map((f) => ({ value: f.key, label: `${f.title}${f.unit ? ` (${f.unit})` : ''}` }))} onChange={(v) => { setFieldKey(v); setValues([]); }} /></label>
                      <label>{t('common.value')}<Select mode="tags" allowClear value={values} onChange={setValues} options={valueOptions} placeholder={t('common.all')} /></label>
                    </div>
                  ) : isOverall ? (
                    <div className="report-param-grid">
                      <label>{t('common.type')}<Select mode="multiple" allowClear showSearch optionFilterProp="label" value={entityTypeCodes} onChange={setEntityTypeCodes} options={entityTypes.map((type) => ({ value: type.code, label: type.title }))} placeholder={t('common.all')} /></label>
                    </div>
                  ) : <div className="panel-note">{t('reports.desc')}</div>}
                </div>
              ) : <Alert type="info" showIcon title={language === 'en' ? 'This report reads the local monitoring data.' : 'این گزارش از داده‌های محلی پایش استفاده می‌کند.'} />}

              {error ? <Alert type="error" showIcon title={t('reports.noMatch')} description={error} /> : null}
              {result ? (
                <div className="print-area report-result">
                  <div className="report-result-head">
                    <div><h3>{result.title}</h3><small>{t('common.date')}: {formatDateTime(result.generatedAtUtc, language)}</small></div>
                    <Tag color="cyan">{result.rows.length} {language === 'en' ? 'rows' : 'سطر'}</Tag>
                  </div>
                  <Table rowKey={(_, index) => String(index)} columns={tableColumns} dataSource={result.rows} pagination={{ pageSize: 12, hideOnSinglePage: true }} size="small" bordered scroll={{ x: 'max-content' }} locale={{ emptyText: t('common.noData') }} />
                </div>
              ) : !error ? <div className="report-empty"><Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('reports.desc')} /></div> : null}
            </>
          )}
        </section>
      </div>
    </div>
  );
}
