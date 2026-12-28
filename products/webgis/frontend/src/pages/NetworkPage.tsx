import { useEffect, useMemo, useState } from 'react';
import { Alert, Button, Card, Col, Descriptions, Empty, InputNumber, Row, Select, Space, Spin, Table, Tag, message } from 'antd';
import { AimOutlined, ApartmentOutlined, PartitionOutlined, SyncOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, ApiError } from '../api';
import type { Catalog, FeatureCollection, FlowDirection, GeoFeature, Me, NetworkInfo, NetworkMember, SetFlowResult, TraceMode, TraceResult } from '../types';
import { PERM } from '../types';
import { faNum, formatJalali, showApiError } from '../utils';
import NetworkFlowMap from './NetworkFlowMap';

const MODE_LABEL: Record<TraceMode, string> = {
  Connected: 'مؤلفه متصل (تمام اعضای متصل به نقطه شروع)',
  Path: 'مسیر بین دو عارضه',
  Upstream: 'بالادست جریان',
  Downstream: 'پایین‌دست جریان',
};
const DIRECTION_LABEL: Record<string, string> = {
  WithDigitized: 'هم‌جهت با هندسه (From → To)',
  AgainstDigitized: 'خلاف جهت هندسه (To → From)',
  Indeterminate: 'نامعین (تعارض جریان)',
  Uninitialized: 'بدون جهت / خارج از دسترس',
};
const DIRECTION_COLOR: Record<string, string> = {
  WithDigitized: 'green', AgainstDigitized: 'blue', Indeterminate: 'orange', Uninitialized: 'default',
};
const ROLE_LABEL: Record<string, string> = {
  Source: 'مبدأ', Sink: 'مقصد', Edge: 'یال (خط)', None: 'گره میانی',
};
const TYPE_LABEL: Record<string, string> = { tower: 'دکل', line: 'خط', substation: 'پست' };

export default function NetworkPage() {
  const queryClient = useQueryClient();
  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const networksQuery = useQuery({ queryKey: ['networks'], queryFn: () => api<{ items: NetworkInfo[] }>('/api/v1/networks') });
  const featuresQuery = useQuery({
    queryKey: ['features', 'network-reference'],
    queryFn: () => api<FeatureCollection>('/api/v1/features?bbox=-180,-90,180,90'),
  });
  const catalogQuery = useQuery({ queryKey: ['catalog'], queryFn: () => api<Catalog>('/api/v1/catalog') });
  const [networkId, setNetworkId] = useState<string | null>(null);
  const [mode, setMode] = useState<TraceMode>('Connected');
  const [fromFeatureId, setFromFeatureId] = useState<string | null>(null);
  const [toFeatureId, setToFeatureId] = useState<string | null>(null);
  const [sourceTypeIds, setSourceTypeIds] = useState<string[] | null>(null);
  const [toleranceMeters, setToleranceMeters] = useState<number>(150);
  const [buildBusy, setBuildBusy] = useState(false);
  const [flowBusy, setFlowBusy] = useState(false);
  const [traceBusy, setTraceBusy] = useState(false);
  const [flowResult, setFlowResult] = useState<SetFlowResult | null>(null);
  const [traceResult, setTraceResult] = useState<TraceResult | null>(null);
  const lastFlowQuery = useQuery({
    queryKey: ['network-flow', networkId],
    queryFn: async () => {
      try { return await api<SetFlowResult>(`/api/v1/networks/${networkId}/flow`); }
      catch (error) {
        if (error instanceof ApiError && error.status === 404) return null;
        throw error;
      }
    },
    enabled: !!networkId, retry: false,
  });

  const permissions = meQuery.data?.permissions ?? {};
  const canSetFlow = !!permissions[PERM.NETWORK_SET_FLOW];
  const canTrace = !!permissions[PERM.NETWORK_TRACE];
  const canManageNetwork = !!permissions[PERM.NETWORK_MANAGE];
  const networks = useMemo(() => networksQuery.data?.items ?? [], [networksQuery.data]);
  const network = networks.find((n) => n.id === networkId) ?? null;
  const referenceRevision = featuresQuery.data?.referenceRevision ?? meQuery.data?.referenceRevision ?? 0;
  const features = featuresQuery.data?.features ?? [];
  const featureById = useMemo(() => new Map(features.map((f) => [f.properties.id, f] as [string, GeoFeature])), [features]);
  const nodes = useMemo(() => (network?.members ?? []).filter((m) => m.role !== 'Edge'), [network]);
  const edges = useMemo(() => (network?.members ?? []).filter((m) => m.role === 'Edge'), [network]);
  const sources = nodes.filter((m) => m.role === 'Source');
  const sinks = nodes.filter((m) => m.role === 'Sink');
  const sourceTypeOptions = useMemo(
    () => (catalogQuery.data?.entityTypes ?? []).filter((type) => type.geometryKind !== 'LineString')
      .map((type) => ({ value: type.id, label: `${type.title} (${type.code}) — ${type.geometryKind === 'Point' ? 'نقطه‌ای' : 'چندضلعی'}` })),
    [catalogQuery.data],
  );

  useEffect(() => {
    if (!networkId && networks.length > 0) setNetworkId(networks[0].id);
  }, [networkId, networks]);

  useEffect(() => {
    setFlowResult(null);
    setTraceResult(null);
    setFromFeatureId(null);
    setToFeatureId(null);
    setMode('Connected');
  }, [networkId]);

  useEffect(() => {
    if (!networkId || !lastFlowQuery.isSuccess) return;
    const data = lastFlowQuery.data;
    if (data && data.networkId !== networkId) return;
    setFlowResult(data ?? null);
  }, [networkId, lastFlowQuery.isSuccess, lastFlowQuery.data]);

  useEffect(() => {
    if (sourceTypeIds !== null) return;
    const candidates = (catalogQuery.data?.entityTypes ?? []).filter((type) => type.geometryKind !== 'LineString');
    if (candidates.length === 0) return;
    const preferred = candidates.find((type) => type.code === 'substation')
      ?? candidates.find((type) => type.title.includes('پست')) ?? candidates[0];
    setSourceTypeIds([preferred.id]);
  }, [catalogQuery.data, sourceTypeIds]);

  const labelOf = (featureId: string | null | undefined) => {
    if (!featureId) return '—';
    const f = featureById.get(featureId);
    if (!f) return featureId.slice(0, 8) + '…';
    return `${f.properties.businessCode} · ${TYPE_LABEL[f.properties.typeCode] ?? f.properties.typeCode}`;
  };
  const roleOf = (featureId: string): string => {
    const member = network?.members.find((m) => m.featureId === featureId);
    return member ? ROLE_LABEL[member.role] ?? member.role : '—';
  };
  const flowCurrent = network?.flowRevision != null && network.flowRevision === referenceRevision;
  const displayedFlowStale = !!flowResult && (flowResult.stale ?? flowResult.referenceRevision !== referenceRevision);

  const runSetFlow = async () => {
    if (!network) return;
    if (!network.build) { message.warning('ابتدا شبکه را با تعیین نوع تجهیزات منبع بسازید'); return; }
    setFlowBusy(true);
    try {
      const result = await api<SetFlowResult>(`/api/v1/networks/${network.id}/set-flow`, { method: 'POST', body: {} });
      setFlowResult(result);
      setTraceResult(null);
      await queryClient.invalidateQueries({ queryKey: ['networks'] });
      await queryClient.invalidateQueries({ queryKey: ['network-flow', network.id] });
      message.success('آنالیز جهت جریان از تجهیزات منبع شبکه انجام و روی نقشه نمایش داده شد');
    } catch (error) { showApiError(error); } finally { setFlowBusy(false); }
  };

  const buildNetwork = async () => {
    if (!network || !canManageNetwork) return;
    if (!sourceTypeIds || sourceTypeIds.length === 0) { message.warning('حداقل یک نوع تجهیز منبع (مثلاً پست انتقال) انتخاب کنید'); return; }
    setBuildBusy(true);
    try {
      await api(`/api/v1/networks/${network.id}/build`, {
        method: 'POST', body: { sourceTypeIds, snapToleranceMeters: toleranceMeters },
      });
      await queryClient.invalidateQueries({ queryKey: ['networks'] });
      await queryClient.invalidateQueries({ queryKey: ['network-flow', network.id] });
      message.success('شبکه از تجهیزات و خطوط ساخته شد؛ جانکشن‌ها تشکیل و جهت جریان از تجهیزات منبع محاسبه شد');
    } catch (error) { showApiError(error); } finally { setBuildBusy(false); }
  };

  const runTrace = async () => {
    if (!network) return;
    if (!fromFeatureId) { message.warning('ابتدا عارضه شروع را انتخاب کنید'); return; }
    if (mode === 'Path' && !toFeatureId) { message.warning('برای تحلیل مسیر، عارضه مقصد را انتخاب کنید'); return; }
    setTraceBusy(true);
    try {
      const result = await api<TraceResult>(`/api/v1/networks/${network.id}/trace`, {
        method: 'POST', body: { mode, fromFeatureId, toFeatureId: mode === 'Path' ? toFeatureId : null },
      });
      setTraceResult(result);
      if (result.diagnostics?.some((d) => d.startsWith('NoPath'))) message.warning('مسیری بین دو عارضه یافت نشد');
      else message.success('تحلیل شبکه انجام شد');
    } catch (error) { showApiError(error); setTraceResult(null); } finally { setTraceBusy(false); }
  };

  const nodeOptions = nodes.map((m: NetworkMember) => ({ value: m.featureId, label: `${labelOf(m.featureId)} — ${ROLE_LABEL[m.role] ?? m.role}` }));
  const traceRows = (traceResult?.elements ?? []).map((id) => ({ key: id, id, label: labelOf(id), role: roleOf(id), type: featureById.get(id)?.properties.typeCode ?? '' }));

  return (
    <div>
      <div className="page-head">
        <div>
          <h1 className="page-title">تحلیل شبکه و جریان</h1>
          <p className="page-sub">ساخت شبکه و جانکشن‌ها از روی تجهیزات و خطوط GIS: نوع تجهیزات منبع (مثلاً پست انتقال) را مشخص کنید تا شبکه ساخته شود و جهت جریان از تجهیزات منبع روی جانکشن‌ها و یال‌ها منتشر شود. نتیجه هر تحلیل با نسخه مرجع داده ذخیره می‌شود؛ در صورت تغییر نسخه، جهت جریان باید دوباره محاسبه شود.</p>
        </div>
        <div className="page-actions">
          <Button icon={<SyncOutlined />} onClick={() => { void queryClient.invalidateQueries({ queryKey: ['networks'] }); }}>به‌روزرسانی</Button>
        </div>
      </div>

      {networksQuery.isLoading || featuresQuery.isLoading ? <div className="center-pad"><Spin size="large" /></div> : null}
      {networksQuery.isError ? <Alert type="error" showIcon title="دریافت شبکه‌ها ناموفق بود" description="ارتباط با سرویس برقرار نشد." action={<Button size="small" onClick={() => { void networksQuery.refetch(); }}>تلاش دوباره</Button>} /> : null}
      {featuresQuery.isError ? <Alert type="error" showIcon title="دریافت عوارض شبکه ناموفق بود" description="برای نمایش نام و انتخاب گره‌ها به داده نقشه نیاز است." /> : null}
      {!networksQuery.isLoading && !networksQuery.isError && networks.length === 0 ? <Card className="page-card"><Empty description="شبکه‌ای برای تحلیل تعریف نشده است" /></Card> : null}

      {network ? (
        <>
          <Card className="page-card" style={{ marginBottom: 16 }}>
            <Row gutter={[16, 16]} align="middle">
              <Col xs={24} md={12}>
                <div className="soft-text">شبکه مورد تحلیل</div>
                <Select
                  aria-label="انتخاب شبکه" style={{ width: '100%', marginTop: 4 }} value={network.id}
                  onChange={(value) => setNetworkId(value)}
                  options={networks.map((n) => ({ value: n.id, label: `${n.title} (${n.code})` }))}
                />
              </Col>
              <Col xs={24} md={12}>
                <Space wrap>
                  <Tag icon={<PartitionOutlined />} color="cyan">نسخه مرجع: {faNum(referenceRevision)}</Tag>
                  {network.build ? (
                    <>
                      <Tag color="cyan">جانکشن‌های شبکه: {faNum(network.build.junctionCount)}</Tag>
                      <Tag>یال‌های شبکه: {faNum(network.build.edgeCount)}</Tag>
                      <Tag color="orange">تجهیزات منبع: {faNum(network.build.sourceCount)}</Tag>
                    </>
                  ) : (
                    <>
                      <Tag color={sources.length > 0 ? 'green' : 'orange'}>مبدأ: {faNum(sources.length)}</Tag>
                      <Tag color={sinks.length > 0 ? 'blue' : 'default'}>مقصد: {faNum(sinks.length)}</Tag>
                      <Tag>یال: {faNum(edges.length)}</Tag>
                    </>
                  )}
                  <Tag color={flowCurrent ? 'green' : 'orange'}>{flowCurrent ? 'جهت جریان برای نسخه مرجع جاری محاسبه شده است' : 'جهت جریان برای نسخه مرجع جاری موجود نیست'}</Tag>
                </Space>
                <div className="soft-text" style={{ marginTop: 8 }}>{network.description}</div>
              </Col>
            </Row>
            <Descriptions size="small" column={{ xs: 1, sm: 2, md: 4 }} style={{ marginTop: 14 }}>
              {network.build ? (
                <>
                  <Descriptions.Item label="زمان ساخت شبکه">{formatJalali(network.build.builtAtUtc)}</Descriptions.Item>
                  <Descriptions.Item label="نسخه مرجع ساخت">{faNum(network.build.referenceRevision)}</Descriptions.Item>
                  <Descriptions.Item label="تلورانس اتصال (متر)">{faNum(network.build.snapToleranceMeters)}</Descriptions.Item>
                  <Descriptions.Item label="تجهیزات منبع">{network.build.sources.length > 0 ? network.build.sources.map((s) => s.businessCode).join('، ') : '—'}</Descriptions.Item>
                </>
              ) : (
                <>
                  <Descriptions.Item label="اعضای فعال">{faNum((network.members ?? []).length)}</Descriptions.Item>
                  <Descriptions.Item label="آخرین محاسبه جریان">{network.flowComputedAtUtc ? formatJalali(network.flowComputedAtUtc) : '—'}</Descriptions.Item>
                  <Descriptions.Item label="نسخه محاسبه جریان">{network.flowRevision != null ? faNum(network.flowRevision) : '—'}</Descriptions.Item>
                  <Descriptions.Item label="گره‌های میانی">{faNum(nodes.filter((n) => n.role === 'None').length)}</Descriptions.Item>
                </>
              )}
            </Descriptions>
          </Card>

          <Card
            className="page-card network-build-card" style={{ marginBottom: 16 }}
            title={<span><ApartmentOutlined /> ساخت شبکه و جانکشن‌ها (Geometric Network)</span>}
            extra={network.build
              ? <Tag color={network.build.stale ? 'orange' : 'green'}>{network.build.stale ? 'داده‌ها بعد از ساخت تغییر کرده‌اند' : 'شبکه ساخته‌شده'}</Tag>
              : <Tag color="orange">شبکه هنوز ساخته نشده است</Tag>}
          >
            <Row gutter={[16, 16]} align="bottom">
              <Col xs={24} md={13}>
                <div className="soft-text">نوع تجهیزات منبع (جریان از این تجهیزات شروع می‌شود؛ مثلاً پست انتقال)</div>
                <Select
                  mode="multiple" aria-label="انتخاب نوع تجهیزات منبع" style={{ width: '100%' }} value={sourceTypeIds ?? []}
                  onChange={(value) => setSourceTypeIds(value)} options={sourceTypeOptions} loading={catalogQuery.isLoading}
                  disabled={!canManageNetwork || buildBusy} placeholder="نوع تجهیز منبع را انتخاب کنید" optionFilterProp="label"
                />
              </Col>
              <Col xs={24} md={6}>
                <div className="soft-text">تلورانس اتصال (متر)</div>
                <InputNumber
                  aria-label="تلورانس اتصال شبکه" min={0} max={5000} step={10} value={toleranceMeters} style={{ width: '100%' }}
                  onChange={(value) => setToleranceMeters(typeof value === 'number' ? value : 150)} disabled={!canManageNetwork || buildBusy}
                />
              </Col>
              <Col xs={24} md={5}>
                <Button
                  type="primary" icon={<ApartmentOutlined />} loading={buildBusy} block
                  disabled={!canManageNetwork || sourceTypeIds === null || sourceTypeIds.length === 0}
                  onClick={() => { void buildNetwork(); }}
                >ساخت / بازسازی شبکه</Button>
              </Col>
            </Row>
            <div className="soft-text" style={{ marginTop: 8, lineHeight: 1.9 }}>
              تجهیزات نقطه‌ای که انتهای خطوط روی آن‌ها قرار می‌گیرد به جانکشن تبدیل می‌شوند؛ انتهای خطوط بدون تجهیز، جانکشن انتهای خط می‌گیرد. تجهیزات منبع (مثل پست‌ها) به جانکشنی که در آن قرار دارند متصل می‌شوند و جهت جریان از آن جانکشن‌ها روی یال‌ها منتشر می‌شود.
            </div>
            {!canManageNetwork ? <Alert type="info" showIcon style={{ marginTop: 10 }} title="برای ساخت/بازسازی شبکه به مجوز مدیریت شبکه (WebGIS.Network.Manage) نیاز دارید." /> : null}
            {network.build ? (
              <>
                <Descriptions size="small" bordered column={{ xs: 1, sm: 2, md: 4 }} style={{ marginTop: 14 }}>
                  <Descriptions.Item label="زمان ساخت شبکه">{formatJalali(network.build.builtAtUtc)}</Descriptions.Item>
                  <Descriptions.Item label="نسخه مرجع ساخت">{faNum(network.build.referenceRevision)}</Descriptions.Item>
                  <Descriptions.Item label="تعداد جانکشن‌ها">{faNum(network.build.junctionCount)}</Descriptions.Item>
                  <Descriptions.Item label="تعداد یال‌ها">{faNum(network.build.edgeCount)}</Descriptions.Item>
                  <Descriptions.Item label="تجهیزات منبع" span={2}>{network.build.sources.length > 0 ? network.build.sources.map((source) => `${source.title ?? 'تجهیز منبع'} · ${source.businessCode}`).join('، ') : '—'}</Descriptions.Item>
                  <Descriptions.Item label="تلورانس اتصال">{faNum(network.build.snapToleranceMeters)} متر</Descriptions.Item>
                  <Descriptions.Item label="تعداد منابع">{faNum(network.build.sourceCount)}</Descriptions.Item>
                </Descriptions>
                {network.build.stale ? <Alert type="warning" showIcon style={{ marginTop: 10 }} title="داده‌های مکانی بعد از ساخت شبکه تغییر کرده‌اند؛ برای همگام‌سازی جانکشن‌ها و یال‌ها دوباره «ساخت / بازسازی شبکه» را بزنید." /> : null}
                {network.build.junctions.length > 0 ? (
                  <div style={{ marginTop: 12 }}>
                    <div className="soft-text" style={{ marginBottom: 6 }}>جانکشن‌های شبکه ساخته‌شده</div>
                    <Table
                      size="small" rowKey="id" dataSource={network.build.junctions} pagination={{ pageSize: 8, hideOnSinglePage: true, showSizeChanger: false }}
                      scroll={{ x: 'max-content' }}
                      columns={[
                        { title: 'کد جانکشن', dataIndex: 'code', key: 'code', render: (value: string) => <strong dir="ltr">{value}</strong> },
                        {
                          title: 'نوع جانکشن', key: 'kind',
                          render: (_: unknown, row) => row.kind === 'equipment' ? <Tag color="cyan">تجهیز نقطه‌ای</Tag> : row.kind === 'source' ? <Tag color="orange">منبع</Tag> : <Tag>انتهای خط</Tag>,
                        },
                        { title: 'تجهیز / عنوان', key: 'title', render: (_: unknown, row) => row.featureId ? (featureById.get(row.featureId)?.properties.businessCode ?? row.title ?? '—') : (row.title ?? '—') },
                        { title: 'درجه (تعداد یال متصل)', dataIndex: 'degree', key: 'degree', render: (value: number) => faNum(value) },
                        {
                          title: 'منبع متصل', key: 'attachedSources',
                          render: (_: unknown, row) => {
                            const attached = network.build!.sources.filter((source) => source.junctionId === row.id);
                            return attached.length > 0 ? attached.map((source) => <Tag key={source.featureId} color="orange">{source.businessCode}</Tag>) : <span className="muted">—</span>;
                          },
                        },
                      ]}
                    />
                  </div>
                ) : null}
              </>
            ) : (
              <Alert
                type="info" showIcon style={{ marginTop: 12 }} title="برای شروع، نوع تجهیزات منبع را انتخاب و «ساخت / بازسازی شبکه» را بزنید"
                description="پس از ساخت، جانکشن‌ها و یال‌ها در همین بخش و روی نقشه نمایش داده می‌شوند و جهت جریان از تجهیزات منبع به‌صورت خودکار محاسبه و ذخیره می‌شود."
              />
            )}
          </Card>

          <Card
            className="page-card network-flow-card" style={{ marginBottom: 16 }}
            title={<span><PartitionOutlined /> نمایش شبکه و جهت جریان</span>}
            extra={flowResult
              ? <Tag color={displayedFlowStale ? 'orange' : 'green'}>{displayedFlowStale ? 'آخرین نتیجه — نیازمند آنالیز مجدد' : 'آخرین نتیجه ذخیره‌شده آنالیز'}</Tag>
              : <Tag>هنوز آنالیزی ذخیره نشده است</Tag>}
          >
            <NetworkFlowMap features={features} network={network} flow={flowResult} build={network.build} height={420} />
            <div className="network-flow-legend">
              <span className="network-legend-item"><i className="legend-dot legend-dot--source" /> منبع جریان</span>
              <span className="network-legend-item"><i className="legend-line legend-line--with" /> هم‌جهت با هندسه (WithDigitized)</span>
              <span className="network-legend-item"><i className="legend-line legend-line--against" /> خلاف جهت هندسه (AgainstDigitized)</span>
              <span className="network-legend-item"><i className="legend-line legend-line--indeterminate" /> نامعین / متعارض</span>
              <span className="network-legend-item"><i className="legend-line legend-line--uninitialized" /> بدون جهت</span>
              <span className="soft-text">پیکان‌های سفید روی یال‌ها جهت جریان را نشان می‌دهند، گره نارنجی جانکشن متصل به تجهیز منبع است و محدوده خط‌چین نارنجی تجهیز منبع (مثلاً پست) را نشان می‌دهد. جهت جریان از آخرین نتیجه ذخیره‌شده نمایش داده می‌شود؛ با تغییر نوع تجهیزات منبع و بازسازی شبکه یا اجرای آنالیز مجدد به‌روزرسانی می‌شود.</span>
            </div>
          </Card>

          <Row gutter={[16, 16]}>
            <Col xs={24} lg={12}>
              <Card className="page-card" title="۱. اجرای آنالیز جهت جریان" extra={<Button type="primary" icon={<SyncOutlined />} loading={flowBusy} disabled={!canSetFlow || !network.build} onClick={() => { void runSetFlow(); }}>اجرای آنالیز جهت جریان</Button>}>
                {!canSetFlow ? <Alert type="info" showIcon style={{ marginBottom: 12 }} title="برای محاسبه جهت جریان به مجوز «تعیین جهت جریان» (WebGIS.Network.SetFlow) نیاز دارید." /> : null}
                {network.build ? (
                  <div className="network-source-field">
                    <div className="soft-text">تجهیزات منبع تعیین‌شده در ساخت شبکه (شروع جریان)</div>
                    <Space wrap>
                      {network.build.sources.length > 0
                        ? network.build.sources.map((source) => <Tag key={source.featureId} color="orange">{source.title ?? 'تجهیز منبع'} · {source.businessCode}</Tag>)
                        : <Tag color="orange">تجهیز منبع قابل دسترسی در این شبکه وجود ندارد</Tag>}
                    </Space>
                    <div className="soft-text">جهت جریان از جانکشن‌های متصل به این تجهیزات منبع روی یال‌های ساخته‌شده منتشر می‌شود. برای تغییر تجهیزات منبع، در بخش «ساخت شبکه و جانکشن‌ها» نوع تجهیز منبع را عوض کنید و شبکه را بازسازی کنید؛ برای اجرای مجدد روی همان شبکه، دکمه «اجرای آنالیز جهت جریان» را بزنید. نتیجه آخر ذخیره می‌شود و بدون اجرای مجدد نیز نمایش داده می‌شود.</div>
                  </div>
                ) : (
                  <Alert type="info" showIcon style={{ marginBottom: 12 }} title="شبکه هنوز ساخته نشده است" description="ابتدا در بخش «ساخت شبکه و جانکشن‌ها» نوع تجهیزات منبع (مثلاً پست انتقال) را انتخاب کنید و «ساخت / بازسازی شبکه» را بزنید؛ سپس این آنالیز به‌صورت خودکار روی تجهیزات منبع اجرا می‌شود." />
                )}
                {flowResult ? (
                  <>
                    <Space wrap style={{ marginBottom: 10 }}>
                      <Tag color="blue">منبع جهت جریان: {flowResult.sourceFeatureIds?.length ? flowResult.sourceFeatureIds.map(labelOf).join('، ') : '—'}</Tag>
                      {displayedFlowStale
                        ? <Tag color="orange">نتیجه آخرین آنالیز برای بازنگری قبلی است؛ برای به‌روزرسانی، آنالیز را دوباره اجرا کنید.</Tag>
                        : <Tag color="green">آخرین نتیجه ذخیره‌شده آنالیز</Tag>}
                    </Space>
                    {flowResult.diagnostics.length > 0 ? <Alert type="warning" showIcon style={{ marginBottom: 12 }} title="هشدارهای محاسبه" description={<ul style={{ margin: 0, paddingInlineStart: 18 }}>{flowResult.diagnostics.map((d, i) => <li key={i}>{d}</li>)}</ul>} /> : null}
                    <Table<FlowDirection>
                      size="small" pagination={{ pageSize: 8, hideOnSinglePage: true, showSizeChanger: false }} rowKey="featureId"
                      dataSource={flowResult.directions}
                      columns={[
                        { title: 'یال خط', key: 'edge', render: (_: unknown, row) => labelOf(row.featureId) },
                        { title: 'جهت جریان', key: 'direction', render: (_: unknown, row) => <Tag color={DIRECTION_COLOR[row.direction] ?? 'default'}>{DIRECTION_LABEL[row.direction] ?? row.direction}</Tag> },
                      ]}
                    />
                    <div className="soft-text" style={{ marginTop: 8 }}>نسخه مرجع نتیجه: {faNum(flowResult.referenceRevision)} · زمان: {formatJalali(flowResult.computedAtUtc)}</div>
                  </>
                ) : (
                  <div className="soft-text">هنوز نتیجه آنالیزی ذخیره نشده است. در بخش «ساخت شبکه و جانکشن‌ها» نوع تجهیزات منبع (مثلاً پست انتقال) را انتخاب و شبکه را بسازید، یا اگر شبکه ساخته شده دکمه «اجرای آنالیز جهت جریان» را بزنید تا جهت جریان محاسبه، ذخیره و روی نقشه نمایش داده شود.</div>
                )}
              </Card>
            </Col>
            <Col xs={24} lg={12}>
              <Card className="page-card" title="۲. تحلیل اتصال و مسیر" extra={<Button type="primary" ghost icon={<AimOutlined />} loading={traceBusy} disabled={!canTrace} onClick={() => { void runTrace(); }}>اجرای تحلیل</Button>}>
                {!canTrace ? <Alert type="info" showIcon style={{ marginBottom: 12 }} title="برای تحلیل شبکه به مجوز «تحلیل مسیر و اتصال» (WebGIS.Network.Trace) نیاز دارید." /> : null}
                <Space direction="vertical" style={{ width: '100%' }} size={10}>
                  <div>
                    <div className="soft-text">حالت تحلیل</div>
                    <Select<TraceMode> aria-label="حالت تحلیل" style={{ width: '100%' }} value={mode} onChange={(value) => { setMode(value); setTraceResult(null); }}
                      options={(Object.keys(MODE_LABEL) as TraceMode[]).map((m) => ({ value: m, label: MODE_LABEL[m] }))} />
                  </div>
                  <div>
                    <div className="soft-text">عارضه شروع</div>
                    <Select aria-label="عارضه شروع" style={{ width: '100%' }} value={fromFeatureId ?? undefined} placeholder="یک گره شبکه انتخاب کنید" onChange={(value) => { setFromFeatureId(value); setTraceResult(null); }} options={nodeOptions} showSearch optionFilterProp="label" />
                  </div>
                  {mode === 'Path' ? (
                    <div>
                      <div className="soft-text">عارضه مقصد</div>
                      <Select aria-label="عارضه مقصد" style={{ width: '100%' }} value={toFeatureId ?? undefined} placeholder="گره مقصد را انتخاب کنید" onChange={(value) => { setToFeatureId(value); setTraceResult(null); }} options={nodeOptions} showSearch optionFilterProp="label" />
                    </div>
                  ) : null}
                  <div className="soft-text">{mode === 'Upstream' || mode === 'Downstream' ? 'این حالت از نتیجه جهت جریانِ همان نسخه مرجع استفاده می‌کند؛ اگر جهت جریان قدیمی باشد ابتدا آن را محاسبه کنید.' : 'تحلیل اتصال و مسیر بر اساس عضویت فعال شبکه در نسخه مرجع جاری انجام می‌شود.'}</div>
                </Space>
                {traceResult ? (
                  <div style={{ marginTop: 14 }}>
                    <Descriptions size="small" column={1} bordered>
                      <Descriptions.Item label="حالت">{MODE_LABEL[traceResult.mode]}</Descriptions.Item>
                      <Descriptions.Item label="نسخه مرجع">{faNum(traceResult.referenceRevision)}</Descriptions.Item>
                      <Descriptions.Item label="استفاده از جهت جریان">{traceResult.flowUsed ? 'بله' : 'خیر'}</Descriptions.Item>
                      <Descriptions.Item label="تعداد عارضه در نتیجه">{faNum(traceRows.length)}</Descriptions.Item>
                      <Descriptions.Item label="زمان اجرا">{formatJalali(traceResult.computedAtUtc)}</Descriptions.Item>
                    </Descriptions>
                    {traceResult.diagnostics.length > 0 ? <Alert type="warning" showIcon style={{ marginTop: 10 }} title={traceResult.diagnostics.join('؛ ')} /> : null}
                    {traceRows.length > 0 ? (
                      <Table size="small" pagination={{ pageSize: 8, hideOnSinglePage: true }} rowKey="key" dataSource={traceRows} style={{ marginTop: 10 }}
                        columns={[
                          { title: 'عارضه', key: 'label', render: (_: unknown, row) => row.label },
                          { title: 'نقش در شبکه', dataIndex: 'role', key: 'role' },
                        ]} />
                    ) : <Empty style={{ marginTop: 12 }} image={Empty.PRESENTED_IMAGE_SIMPLE} description="عارضه‌ای در نتیجه این تحلیل نیست" />}
                  </div>
                ) : null}
              </Card>
            </Col>
          </Row>
        </>
      ) : null}
    </div>
  );
}
