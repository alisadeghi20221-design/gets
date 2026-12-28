import { useMemo, useState } from 'react';
import { Alert, Button, Card, Empty, Form, Select, Space, Spin, Table, Tabs, message } from 'antd';
import type { TableProps } from 'antd';
import { PlayCircleOutlined, PrinterOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api';
import type { Catalog, EntityType, ReportColumn, ReportDefinition, ReportResult } from '../types';
import { apiErrorMessage, faNum, formatJalali, showApiError } from '../utils';

function formatCell(value: unknown): React.ReactNode {
  if (value === null || value === undefined || value === '') return <span className="muted">—</span>;
  if (typeof value === 'boolean') return value ? 'بله' : 'خیر';
  if (typeof value === 'number') return <span>{new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 6 }).format(value)}</span>;
  if (typeof value === 'object') return <span dir="ltr" className="cell-json">{JSON.stringify(value)}</span>;
  return <span>{faNum(String(value))}</span>;
}

function ReportRunner({ definition, entityTypes, typesLoading, typesError }: {
  definition: ReportDefinition;
  entityTypes: EntityType[];
  typesLoading: boolean;
  typesError: boolean;
}) {
  const isLayer = definition.code.toLowerCase() === 'layer';
  const [entityTypeCodes, setEntityTypeCodes] = useState<string[]>([]);
  const [entityTypeCode, setEntityTypeCode] = useState<string | undefined>();
  const [fieldKey, setFieldKey] = useState<string | undefined>();
  const [values, setValues] = useState<string[]>([]);
  const [result, setResult] = useState<ReportResult | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [running, setRunning] = useState(false);

  const selectedType = entityTypes.find((t) => t.code === entityTypeCode);
  const fields = selectedType?.schema?.fields ?? [];
  const selectedField = fields.find((f) => f.key === fieldKey);

  const valueOptions = useMemo(
    () => (selectedField?.enumValues ?? []).map((v) => ({ value: v.code, label: `${v.title} (${v.code})` })),
    [selectedField],
  );

  const run = async () => {
    if (isLayer && (!entityTypeCode || !fieldKey)) {
      message.warning('برای اجرای گزارش ابتدا نوع عارضه و فیلد را انتخاب کنید');
      return;
    }
    let parameters: Record<string, unknown>;
    if (isLayer) {
      parameters = { entityTypeCode, fieldKey, ...(values.length > 0 ? { values } : {}) };
    } else if (definition.code.toLowerCase() === 'overall') {
      parameters = entityTypeCodes.length > 0 ? { entityTypeCodes } : {};
    } else {
      parameters = {};
    }
    setRunning(true);
    setError(null);
    try {
      const data = await api<ReportResult>(`/api/v1/reports/${encodeURIComponent(definition.code)}/execute`, {
        method: 'POST',
        body: { parameters },
      });
      setResult({ title: data?.title ?? definition.title, columns: data?.columns ?? [], rows: data?.rows ?? [], generatedAtUtc: data?.generatedAtUtc ?? '' });
    } catch (err) {
      showApiError(err);
      setError(apiErrorMessage(err, 'اجرای گزارش ناموفق بود'));
      setResult(null);
    } finally {
      setRunning(false);
    }
  };

  const columns: TableProps<Record<string, any>>['columns'] = (result?.columns ?? []).map((col: ReportColumn) => ({
    title: col.title || col.key,
    dataIndex: col.key,
    key: col.key,
    render: (value: unknown) => formatCell(value),
  }));

  return (
    <div>
      {definition.description ? <p className="report-desc">{definition.description}</p> : null}

      <div className="report-params no-print">
        <Form layout="vertical" requiredMark={false} onFinish={() => { void run(); }}>
          {isLayer ? (
            <div className="report-param-grid">
              <Form.Item label="نوع عارضه" required style={{ marginBottom: 0 }}>
                <Select
                  showSearch optionFilterProp="label" placeholder="انتخاب نوع عارضه" loading={typesLoading}
                  value={entityTypeCode}
                  onChange={(value) => { setEntityTypeCode(value); setFieldKey(undefined); setValues([]); }}
                  options={entityTypes.map((t) => ({ value: t.code, label: t.title }))}
                  notFoundContent={typesLoading ? <Spin size="small" /> : 'نوعی یافت نشد'}
                  aria-label="نوع عارضه"
                />
              </Form.Item>
              <Form.Item label="فیلد مورد گزارش" required style={{ marginBottom: 0 }}>
                <Select
                  showSearch optionFilterProp="label" placeholder={entityTypeCode ? 'انتخاب فیلد' : 'ابتدا نوع عارضه را انتخاب کنید'}
                  disabled={!entityTypeCode} value={fieldKey}
                  onChange={(value) => { setFieldKey(value); setValues([]); }}
                  options={fields.map((f) => ({ value: f.key, label: `${f.title}${f.unit ? ` (${f.unit})` : ''}` }))}
                  notFoundContent={selectedType ? 'فیلدی تعریف نشده است' : undefined}
                  aria-label="فیلد مورد گزارش"
                />
              </Form.Item>
              <Form.Item label="مقادیر مجاز (اختیاری)" style={{ marginBottom: 0 }}>
                <Select
                  mode="tags" allowClear tokenSeparators={[',', '،']} placeholder="خالی یعنی همه مقادیر؛ برای افزودن Enter بزنید"
                  disabled={!fieldKey} value={values} onChange={(v) => setValues(v)} options={valueOptions}
                  notFoundContent={null} aria-label="مقادیر مجاز"
                />
              </Form.Item>
            </div>
          ) : definition.code.toLowerCase() === 'overall' ? (
            <div className="report-param-grid">
              <Form.Item label="انواع عارضه (اختیاری)" style={{ marginBottom: 0 }}>
                <Select
                  mode="multiple" allowClear showSearch optionFilterProp="label" placeholder="خالی یعنی همه انواع عوارض"
                  loading={typesLoading} value={entityTypeCodes} onChange={(v) => setEntityTypeCodes(v)}
                  options={entityTypes.map((t) => ({ value: t.code, label: t.title }))}
                  notFoundContent={typesLoading ? <Spin size="small" /> : 'نوعی یافت نشد'}
                  aria-label="انواع عارضه"
                />
              </Form.Item>
              <div className="soft-text report-param-hint">با انتخاب یک یا چند نوع عارضه، گزارش فقط برای همان انواع محاسبه می‌شود. بدون انتخاب، همه انواع موجود در نظر گرفته می‌شوند.</div>
            </div>
          ) : (
            <div className="soft-text" style={{ marginBottom: 12 }}>این گزارش پارامتر ورودی ندارد؛ برای مشاهده نتایج دکمه «اجرای گزارش» را بزنید.</div>
          )}

          {typesError && (isLayer || definition.code.toLowerCase() === 'overall') ? (
            <Alert type="warning" showIcon style={{ marginBottom: 12 }} title="فهرست انواع عارضه و فیلدها در دسترس نیست؛ ممکن است برخی گزینه‌ها نمایش داده نشوند." />
          ) : null}

          <Space wrap>
            <Button type="primary" htmlType="submit" icon={<PlayCircleOutlined />} loading={running}>اجرای گزارش</Button>
            <Button icon={<PrinterOutlined />} disabled={!result} onClick={() => window.print()}>چاپ</Button>
          </Space>
        </Form>
      </div>

      {error ? <Alert type="error" showIcon title="اجرای گزارش ناموفق بود" description={error} style={{ marginTop: 14 }} /> : null}

      {result ? (
        <Card className="print-area report-result" size="small" title={
          <div className="report-result-head">
            <strong>{result.title}</strong>
            <span className="soft-text">تاریخ تولید: {formatJalali(result.generatedAtUtc)} · {faNum(result.rows.length)} سطر</span>
          </div>
        }>
          <Table<Record<string, any>>
            rowKey={(_row, index) => String(index)}
            columns={columns}
            dataSource={result.rows}
            loading={running}
            pagination={false}
            bordered
            size="small"
            scroll={{ x: 'max-content' }}
            locale={{ emptyText: 'نتیجه‌ای برای نمایش وجود ندارد' }}
          />
        </Card>
      ) : !error ? (
        <div className="report-empty">
          <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="هنوز گزارشی اجرا نشده است؛ پارامترها را انتخاب و «اجرای گزارش» را بزنید." />
        </div>
      ) : null}
    </div>
  );
}

export default function ReportsPage() {
  const reportsQuery = useQuery({ queryKey: ['reports'], queryFn: () => api<{ items: ReportDefinition[] }>('/api/v1/reports') });
  const catalogQuery = useQuery({ queryKey: ['catalog'], queryFn: () => api<Catalog>('/api/v1/catalog') });
  const reports = reportsQuery.data?.items ?? [];
  const reportsError = reportsQuery.isError ? apiErrorMessage(reportsQuery.error, 'دریافت فهرست گزارش‌ها ناموفق بود') : null;
  return (
    <div>
      <div className="page-head no-print">
        <div>
          <h1 className="page-title">گزارش‌ها</h1>
          <p className="page-sub">گزارش‌های تحلیلی داده‌های مکانی را با انتخاب پارامترهای موردنظر اجرا کنید، نتیجه را در قالب جدول مشاهده و در صورت نیاز چاپ نمایید. تاریخ تولید گزارش‌ها به وقت تهران و شمسی نمایش داده می‌شود.</p>
        </div>
      </div>

      <Card className="page-card report-tabs">
        {reportsError ? (
          <Alert type="error" showIcon title="دریافت فهرست گزارش‌ها ناموفق بود" description={reportsError}
            action={<Button size="small" onClick={() => { void reportsQuery.refetch(); }}>تلاش دوباره</Button>} />
        ) : reportsQuery.isLoading ? (
          <div className="center-pad"><Spin tip="در حال بارگذاری گزارش‌ها…"><div style={{ height: 60, width: 180 }} /></Spin></div>
        ) : reports.length === 0 ? (
          <Empty description="گزارشی برای اجرا تعریف نشده است" />
        ) : (
          <Tabs
            className="report-tabs-inner"
            defaultActiveKey={reports[0].code}
            items={reports.map((report) => ({
              key: report.code,
              label: report.title,
              children: (
                <ReportRunner
                  definition={report}
                  entityTypes={catalogQuery.data?.entityTypes ?? []}
                  typesLoading={catalogQuery.isLoading}
                  typesError={catalogQuery.isError}
                />
              ),
            }))}
          />
        )}
      </Card>
    </div>
  );
}
