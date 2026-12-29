import { useEffect, useMemo, useState } from 'react';
import {
  Alert, Button, Card, Form, Input, InputNumber, Modal, Popconfirm, Select, Space, Spin, Switch, Table, Tag, Tooltip, message,
} from 'antd';
import type { TableProps } from 'antd';
import {
  CloudUploadOutlined, DeleteOutlined, EditOutlined, ExperimentOutlined, EyeOutlined,
  PlusOutlined, ReloadOutlined, StopOutlined,
} from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, apiWithMeta, ApiError } from '../api';
import type {
  BasemapAdminDetail, BasemapAdminListItem, BasemapCacheSettings, BasemapConnectionsResponse, BasemapRevisionAdmin, BasemapState, BasemapTestResult,
} from '../types';
import { apiErrorMessage, faNum, formatJalali, showApiError } from '../utils';
import BasemapPreviewModal from '../components/BasemapPreviewModal';

const STATE_LABEL: Record<BasemapState, string> = {
  draft: 'پیش‌نویس', active: 'فعال', disabled: 'غیرفعال', archived: 'بایگانی',
};
const STATE_COLOR: Record<BasemapState, string> = {
  draft: 'default', active: 'green', disabled: 'orange', archived: 'red',
};
const WORLD_EXTENT = [-20037508.342789244, -20037508.342789244, 20037508.342789244, 20037508.342789244];
const XYZ_FIELDS = ['patternKey', 'gridKey', 'minZoom', 'maxZoom', 'tileSizeKey'];
const WMTS_FIELDS = ['layer', 'style', 'format', 'matrixSet'];

function clearOtherProtocolFields(protocol: string | undefined) {
  const clear = protocol === 'xyz' ? WMTS_FIELDS : XYZ_FIELDS;
  return Object.fromEntries(clear.map((key) => [key, undefined]));
}

export default function BasemapAdminPage() {
  const queryClient = useQueryClient();
  const [form] = Form.useForm();
  const [cacheForm] = Form.useForm();
  const [detail, setDetail] = useState<BasemapAdminDetail | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [editorOpen, setEditorOpen] = useState(false);
  const [editorId, setEditorId] = useState<string | null>(null);
  const [editorEtag, setEditorEtag] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [previewOpen, setPreviewOpen] = useState(false);
  const [discovery, setDiscovery] = useState<any>(null);
  const [discoveryLoading, setDiscoveryLoading] = useState(false);
  const [discoveryError, setDiscoveryError] = useState<string | null>(null);
  const [discoveryTick, setDiscoveryTick] = useState(0);
  const [cacheSaving, setCacheSaving] = useState(false);

  const listQuery = useQuery({
    queryKey: ['basemap-admin'],
    queryFn: () => api<{ items: BasemapAdminListItem[] }>('/api/webgis/v1/admin/basemaps'),
  });
  const connectionsQuery = useQuery({
    queryKey: ['basemap-connections'],
    queryFn: () => api<BasemapConnectionsResponse>('/api/webgis/v1/admin/basemaps/connections'),
  });
  const cacheSettingsQuery = useQuery({
    queryKey: ['basemap-cache-settings'],
    queryFn: () => api<BasemapCacheSettings>('/api/webgis/v1/admin/basemaps/cache-settings'),
  });
  const items = listQuery.data?.items ?? [];
  const connections = connectionsQuery.data?.items ?? [];
  const policies = connectionsQuery.data?.policies ?? [];
  const protocol = Form.useWatch('protocol', form);
  const connectionKey = Form.useWatch('connectionKey', form);
  const gridKey = Form.useWatch('gridKey', form);
  const layerKey = Form.useWatch('layer', form);
  const matrixSetKey = Form.useWatch('matrixSet', form);

  useEffect(() => {
    const data = cacheSettingsQuery.data;
    if (!data) return;
    cacheForm.setFieldsValue({
      ttlSeconds: data.ttlSeconds,
      maxSizeMb: data.maxBytes / (1024 * 1024),
    });
  }, [cacheSettingsQuery.data, cacheForm]);

  const refreshLists = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['basemap-admin'] }),
      queryClient.invalidateQueries({ queryKey: ['basemaps'] }),
      queryClient.invalidateQueries({ queryKey: ['catalog'] }),
    ]);
  };

  const saveCacheSettings = async () => {
    const values = await cacheForm.validateFields();
    setCacheSaving(true);
    try {
      const result = await apiWithMeta<BasemapCacheSettings>('/api/webgis/v1/admin/basemaps/cache-settings', {
        method: 'PUT',
        headers: { 'If-Match': cacheSettingsQuery.data?.etag ?? '' },
        body: {
          ttlSeconds: values.ttlSeconds,
          maxBytes: Math.round(values.maxSizeMb * 1024 * 1024),
        },
      });
      queryClient.setQueryData(['basemap-cache-settings'], result.data);
      message.success('تنظیمات کش سروری ذخیره شد');
    } catch (error) {
      showApiError(error);
      await cacheSettingsQuery.refetch();
    } finally {
      setCacheSaving(false);
    }
  };

  const loadDetail = async (id: string) => {
    const fresh = await api<BasemapAdminDetail>(`/api/webgis/v1/admin/basemaps/${id}`);
    setDetail(fresh);
    return fresh;
  };

  useEffect(() => {
    if (!editorOpen || !connectionKey) {
      setDiscovery(null);
      setDiscoveryError(null);
      return;
    }
    let cancelled = false;
    setDiscoveryLoading(true);
    setDiscoveryError(null);
    api<any>('/api/webgis/v1/admin/basemaps/discover', { method: 'POST', body: { connectionKey } })
      .then((data) => { if (!cancelled) setDiscovery(data); })
      .catch((error) => { if (!cancelled) { setDiscovery(null); setDiscoveryError(apiErrorMessage(error, 'کشف گزینه‌های اتصال ناموفق بود')); } })
      .finally(() => { if (!cancelled) setDiscoveryLoading(false); });
    return () => { cancelled = true; };
  }, [editorOpen, connectionKey, discoveryTick]);

  // Normalize dynamic choices once the server-side discovery metadata arrives.
  useEffect(() => {
    if (!editorOpen || !discovery) return;
    if (discovery.protocol === 'xyz') {
      const patterns = discovery.patterns ?? [];
      const grids = discovery.grids ?? [];
      const values: Record<string, any> = {};
      const currentPattern = form.getFieldValue('patternKey');
      if (!patterns.some((p: any) => p.key === currentPattern)) values.patternKey = patterns[0]?.key;
      let currentGrid = form.getFieldValue('gridKey');
      if (!grids.some((g: any) => g.key === currentGrid)) { currentGrid = grids[0]?.key; values.gridKey = currentGrid; }
      const grid = grids.find((g: any) => g.key === currentGrid);
      if (grid) {
        const minZoom = form.getFieldValue('minZoom');
        const maxZoom = form.getFieldValue('maxZoom');
        if (typeof minZoom !== 'number') values.minZoom = grid.minZoom;
        if (typeof maxZoom !== 'number') values.maxZoom = grid.maxZoom;
        const sizeKey = form.getFieldValue('tileSizeKey');
        if (!grid.tileSizes.some((s: number[]) => `${s[0]}x${s[1]}` === sizeKey)) values.tileSizeKey = `${grid.tileSizes[0][0]}x${grid.tileSizes[0][1]}`;
      }
      if (Object.keys(values).length > 0) form.setFieldsValue(values);
    } else if (discovery.protocol === 'wmts') {
      const layers = discovery.layers ?? [];
      if (layers.length === 0) return;
      let layer = layers.find((l: any) => l.identifier === form.getFieldValue('layer')) ?? layers[0];
      const values: Record<string, any> = {};
      if (layer.identifier !== form.getFieldValue('layer')) values.layer = layer.identifier;
      if (!layer.styles.some((s: any) => s.identifier === form.getFieldValue('style'))) values.style = (layer.styles.find((s: any) => s.isDefault) ?? layer.styles[0])?.identifier;
      if (!layer.formats.includes(form.getFieldValue('format'))) values.format = layer.formats.includes('image/png') ? 'image/png' : layer.formats[0];
      if (!layer.matrixSets.some((m: any) => m.identifier === form.getFieldValue('matrixSet'))) values.matrixSet = layer.matrixSets[0]?.identifier;
      if (Object.keys(values).length > 0) form.setFieldsValue(values);
    }
  }, [editorOpen, discovery, form]);

  const applyServerFieldErrors = (error: unknown) => {
    if (!(error instanceof ApiError)) { showApiError(error); return; }
    if (error.fieldErrors) {
      const fields = Object.entries(error.fieldErrors).flatMap(([rawKey, errors]) => {
        let key = rawKey.replace(/^options\./, '');
        if (key === 'tileSize') key = 'tileSizeKey';
        if (!['title', 'sortOrder', 'protocol', 'connectionKey', 'attribution', 'policyKey', 'allowCache', 'allowPrint', 'extent', ...XYZ_FIELDS, ...WMTS_FIELDS].includes(key)) return [];
        return [{ name: key, errors }];
      });
      if (fields.length > 0) form.setFields(fields as any);
    }
    showApiError(error);
  };

  const openEditor = async (item: BasemapAdminListItem | null) => {
    form.resetFields();
    setDiscovery(null);
    setDiscoveryError(null);
    if (item) {
      const fresh = await loadDetail(item.id);
      const revision = fresh.draft?.revision ?? fresh.liveRevision ?? fresh.latestRevision ?? null;
      setEditorId(item.id);
      setEditorEtag(fresh.etag);
      form.setFieldsValue(revision ? revisionToForm(revision) : defaultForm(connections, policies));
    } else {
      setEditorId(null);
      setEditorEtag(null);
      form.setFieldsValue(defaultForm(connections, policies));
    }
    setEditorOpen(true);
  };

  const submitEditor = async () => {
    const values = await form.validateFields();
    const tileSizeKey = String(values.tileSizeKey ?? '');
    const tileSize = tileSizeKey.split('x').map(Number);
    const options = values.protocol === 'xyz'
      ? { patternKey: values.patternKey, gridKey: values.gridKey, minZoom: values.minZoom, maxZoom: values.maxZoom, tileSize }
      : { layer: values.layer, style: values.style, format: values.format, matrixSet: values.matrixSet };
    const body = {
      title: values.title, sortOrder: values.sortOrder, protocol: values.protocol, connectionKey: values.connectionKey,
      attribution: values.attribution, policyKey: values.policyKey, allowCache: !!values.allowCache, allowPrint: !!values.allowPrint,
      extent: values.extent, options,
    };
    setSaving(true);
    try {
      const result = editorId
        ? await apiWithMeta<BasemapAdminDetail>(`/api/webgis/v1/admin/basemaps/${editorId}/draft`, {
          method: 'PUT', headers: { 'If-Match': editorEtag ?? '' }, body,
        })
        : await apiWithMeta<BasemapAdminDetail>('/api/webgis/v1/admin/basemaps', { method: 'POST', body });
      setDetail(result.data);
      message.success(editorId ? 'پیش‌نویس جدید ذخیره شد؛ نسخه منتشرشده تا انتشار موفق تغییر نمی‌کند' : 'نقشه پایه به‌صورت پیش‌نویس ایجاد شد');
      setEditorOpen(false);
      await refreshLists();
    } catch (error) {
      applyServerFieldErrors(error);
      if (error instanceof ApiError && error.status === 412) {
        message.error('نسخه منبع توسط مدیر دیگری تغییر کرده است؛ فهرست را تازه کنید و دوباره تلاش کنید.');
        await refreshLists();
      }
    } finally {
      setSaving(false);
    }
  };

  const runDetailAction = async (id: string, action: 'publish' | 'disable' | 'archive', successText: string) => {
    setBusyId(id);
    try {
      const fresh = await loadDetail(id);
      const body = action === 'publish' ? { revision: fresh.draft?.proposedRevision ?? fresh.publishedRevision } : undefined;
      const result = await apiWithMeta<BasemapAdminDetail>(`/api/webgis/v1/admin/basemaps/${id}/${action}`, {
        method: 'POST', headers: { 'If-Match': fresh.etag }, body,
      });
      setDetail(result.data);
      message.success(successText);
      await refreshLists();
    } catch (error) {
      showApiError(error);
      await refreshLists().catch(() => undefined);
      await loadDetail(id).catch(() => undefined);
    } finally {
      setBusyId(null);
    }
  };

  const runTest = async (id: string) => {
    setBusyId(id);
    try {
      const fresh = await loadDetail(id);
      if (!fresh.draft) { message.warning('برای آزمون ابتدا یک پیش‌نویس ذخیره کنید'); return; }
      const result = await apiWithMeta<BasemapTestResult>(`/api/webgis/v1/admin/basemaps/${id}/test`, {
        method: 'POST', headers: { 'If-Match': fresh.etag }, body: { revision: fresh.draft.proposedRevision },
      });
      if (result.data.passed) message.success(`آزمون موفق بود: ${result.data.detail}`);
      else message.warning(`آزمون ناموفق (${result.data.code}): ${result.data.detail}`);
      await loadDetail(id);
      await refreshLists();
    } catch (error) {
      showApiError(error);
      await loadDetail(id).catch(() => undefined);
    } finally {
      setBusyId(null);
    }
  };

  const openPreview = async (id: string) => {
    try {
      const fresh = await loadDetail(id);
      if (!fresh.draft) { message.warning('برای پیش‌نمایش ابتدا یک پیش‌نویس ذخیره کنید'); return; }
      setPreviewOpen(true);
    } catch (error) { showApiError(error); }
  };

  const columns: TableProps<BasemapAdminListItem>['columns'] = [
    {
      title: 'نام نقشه پایه', dataIndex: 'title', key: 'title', width: 230,
      render: (title: string, row) => (
        <div>
          <strong>{title || 'بدون عنوان'}</strong>
          <div className="tag-row" style={{ marginTop: 4 }}>
            <Tag color={STATE_COLOR[row.state]}>{STATE_LABEL[row.state]}</Tag>
            {row.publishedRevision ? <Tag color="blue">منتشرشده r{faNum(row.publishedRevision)}</Tag> : null}
            {row.draftRevision ? <Tag color="purple">پیش‌نویس r{faNum(row.draftRevision)}</Tag> : null}
          </div>
        </div>
      ),
    },
    {
      title: 'پروتکل / اتصال تأییدشده', key: 'protocol', width: 220,
      render: (_, row) => (
        <div>
          <Tag color={row.protocol === 'wmts' ? 'geekblue' : 'cyan'}>{row.protocol ? row.protocol.toUpperCase() : '—'}</Tag>
          <div>{row.connectionLabel || '—'}</div>
          <div className="soft-text"><span dir="ltr">{row.connectionKey || '—'}</span> · {row.serviceKind || '—'}</div>
        </div>
      ),
    },
    { title: 'CRS', dataIndex: 'crs', key: 'crs', width: 105, render: (v: string) => <span dir="ltr">{v || '—'}</span> },
    { title: 'ترتیب', dataIndex: 'sortOrder', key: 'sortOrder', width: 80, render: (v: number) => faNum(v) },
    {
      title: 'آخرین آزمون', key: 'test', width: 180,
      render: (_, row) => row.lastTestPassed == null ? <span className="muted">آزمونی ثبت نشده</span> : (
        <div>
          <Tag color={row.lastTestPassed ? 'green' : 'red'}>{row.lastTestPassed ? 'موفق' : 'ناموفق'}</Tag>
          {row.lastTestCode && !row.lastTestPassed ? <span className="mono" dir="ltr">{row.lastTestCode}</span> : null}
          <div className="soft-text">{formatJalali(row.lastTestAtUtc)}</div>
        </div>
      ),
    },
    { title: 'آخرین تغییر', dataIndex: 'updatedAtUtc', key: 'updatedAtUtc', width: 155, render: (v: string) => formatJalali(v) },
    {
      title: 'عملیات', key: 'actions', width: 430, fixed: 'left',
      render: (_, row) => {
        const busy = busyId === row.id;
        return (
          <Space size={6} wrap>
            <Button size="small" icon={<EditOutlined />} loading={busy} onClick={() => { void openEditor(row); }}>ویرایش / پیش‌نویس</Button>
            <Tooltip title={row.draftRevision ? 'آزمون اتصال، مجوز، grid و تصویر نمونه برای پیش‌نویس فعلی' : 'ابتدا پیش‌نویس بسازید'}>
              <Button size="small" icon={<ExperimentOutlined />} loading={busy} disabled={!row.draftRevision || (!!busyId && !busy)} onClick={() => { void runTest(row.id); }}>آزمون</Button>
            </Tooltip>
            <Tooltip title={row.draftRevision ? 'پیش‌نمایش مستقل در محدوده منبع و دریافت رسید تصویر' : 'ابتدا پیش‌نویس بسازید'}>
              <Button size="small" icon={<EyeOutlined />} disabled={!row.draftRevision || (!!busyId && !busy)} onClick={() => { void openPreview(row.id); }}>پیش‌نمایش</Button>
            </Tooltip>
            <Popconfirm
              title="انتشار نسخه پیش‌نویس" description="نسخه پیش‌نویس فعلی فقط با آزمون موفق و تأیید پیش‌نمایش معتبر منتشر می‌شود. ادامه می‌دهید؟"
              okText="انتشار" cancelText="انصراف" disabled={!row.draftRevision || busy}
              onConfirm={() => runDetailAction(row.id, 'publish', 'نسخه جدید با موفقیت منتشر و کاتالوگ اعلان شد')}
            >
              <Button size="small" type="primary" icon={<CloudUploadOutlined />} loading={busy} disabled={!row.draftRevision || row.state === 'archived'}>انتشار</Button>
            </Popconfirm>
            <Popconfirm
              title="غیرفعال‌سازی نقشه پایه" description="خواندن جدید حتی از cache فوراً متوقف می‌شود و کلاینت‌ها لایه را حذف می‌کنند. ادامه می‌دهید؟"
              okText="غیرفعال‌سازی" cancelText="انصراف" disabled={row.state === 'disabled' || row.state === 'archived' || busy}
              onConfirm={() => runDetailAction(row.id, 'disable', 'نقشه پایه غیرفعال شد')}
            >
              <Button size="small" danger icon={<StopOutlined />} loading={busy} disabled={row.state === 'disabled' || row.state === 'archived'}>غیرفعال</Button>
            </Popconfirm>
            <Popconfirm
              title="بایگانی نقشه پایه" description="حذف منطقی انجام می‌شود؛ سوابق و پروفایل‌های کاربران حذف یا بازنویسی نمی‌شوند. ادامه می‌دهید؟"
              okText="بایگانی" cancelText="انصراف" okButtonProps={{ danger: true }} disabled={row.state === 'archived' || busy}
              onConfirm={() => runDetailAction(row.id, 'archive', 'نقشه پایه بایگانی شد؛ سوابق حفظ شدند')}
            >
              <Button size="small" danger icon={<DeleteOutlined />} loading={busy} disabled={row.state === 'archived'}>بایگانی</Button>
            </Popconfirm>
          </Space>
        );
      },
    },
  ];

  const selectedGrid = useMemo(() => {
    if (!discovery || discovery.protocol !== 'xyz') return null;
    return (discovery.grids ?? []).find((g: any) => g.key === gridKey) ?? null;
  }, [discovery, gridKey]);
  const selectedLayer = useMemo(() => {
    if (!discovery || discovery.protocol !== 'wmts') return null;
    return (discovery.layers ?? []).find((l: any) => l.identifier === layerKey) ?? null;
  }, [discovery, layerKey]);
  const selectedMatrixSet = selectedLayer ? selectedLayer.matrixSets.find((m: any) => m.identifier === matrixSetKey) : null;

  return (
    <div>
      <div className="page-head">
        <div>
          <h1 className="page-title">مدیریت نقشه‌های پایه</h1>
          <p className="page-sub">
            منابع WMTS و XYZ فقط از طریق اتصال‌های تأییدشده سرور مدیریت می‌شوند. ایجاد یا ویرایش، پیش‌نویس جدید می‌سازد؛ نسخه منتشرشده تا انتشار موفق تغییر نمی‌کند. انتشار نیازمند آزمون موفق و تأیید پیش‌نمایش برای همان تنظیمات است.
          </p>
        </div>
        <div className="page-actions">
          <Button icon={<ReloadOutlined />} onClick={() => { void listQuery.refetch(); void connectionsQuery.refetch(); }} loading={listQuery.isFetching}>به‌روزرسانی</Button>
          <Tooltip title={connections.length === 0 ? 'هیچ اتصال مجازی در پیکربندی سرور تعریف نشده است؛ افزودن میزبان جدید وظیفه مسئول استقرار است' : 'ایجاد پیش‌نویس نقشه پایه'}>
            <Button type="primary" icon={<PlusOutlined />} disabled={connections.length === 0} onClick={() => { void openEditor(null); }}>ایجاد نقشه پایه</Button>
          </Tooltip>
        </div>
      </div>

      <Card
        className="page-card"
        title="تنظیمات کش سروری"
        style={{ marginBottom: 12 }}
        extra={<Button type="primary" loading={cacheSaving} disabled={!cacheSettingsQuery.data} onClick={() => { void saveCacheSettings(); }}>ذخیره تنظیمات کش</Button>}
      >
        {cacheSettingsQuery.isError ? (
          <Alert type="error" showIcon title="دریافت تنظیمات کش ناموفق بود" description={apiErrorMessage(cacheSettingsQuery.error)}
            action={<Button size="small" onClick={() => { void cacheSettingsQuery.refetch(); }}>تلاش دوباره</Button>} />
        ) : null}
        {cacheSettingsQuery.isLoading ? (
          <div className="center-pad"><Spin size="small" /> در حال دریافت تنظیمات کش…</div>
        ) : (
          <Form form={cacheForm} layout="vertical" autoComplete="off" requiredMark>
            <div className="two-col">
              <Form.Item name="ttlSeconds" label="مدت نگهداری تایل در کش (ثانیه)"
                rules={[
                  { required: true, type: 'number', message: 'مدت نگهداری را وارد کنید' },
                  { type: 'number', min: 0, max: 86400, message: 'مقدار باید بین ۰ تا ۸۶۴۰۰ ثانیه باشد' },
                ]}>
                <InputNumber min={0} max={86400} precision={0} style={{ width: '100%' }} aria-label="مدت نگهداری تایل در کش (ثانیه)" />
              </Form.Item>
              <Form.Item name="maxSizeMb" label="حداکثر حجم کش (مگابایت)"
                rules={[
                  { required: true, type: 'number', message: 'حداکثر حجم کش را وارد کنید' },
                  { type: 'number', min: 0, max: 1048576, message: 'مقدار باید بین ۰ تا ۱۰۴۸۵۷۶ مگابایت باشد' },
                ]}>
                <InputNumber min={0} max={1048576} precision={2} style={{ width: '100%' }} aria-label="حداکثر حجم کش (مگابایت)" />
              </Form.Item>
            </div>
            <div className="soft-text">
              مقدار صفر کش مشترک سروری را غیرفعال می‌کند. تغییرات برای درخواست‌های بعدی اعمال می‌شود و فقط وقتی کش فعال است به کار می‌رود که گزینه «اجازه cache مشترک سروری» در همان نقشه و سیاست دسترسی آن نیز مجاز باشد.
            </div>
          </Form>
        )}
      </Card>

      {connectionsQuery.isError ? (
        <Alert type="error" showIcon title="دریافت اتصال‌ها و سیاست‌های مجاز ناموفق بود" description={apiErrorMessage(connectionsQuery.error)} style={{ marginBottom: 12 }}
          action={<Button size="small" onClick={() => { void connectionsQuery.refetch(); }}>تلاش دوباره</Button>} />
      ) : null}
      {connectionsQuery.isSuccess && connections.length === 0 ? (
        <Alert type="info" showIcon title="هیچ alias اتصال مجازی پیکربندی نشده است"
          description="مسئول استقرار باید اتصال سازمانی/عملیاتی، مسیرها، سیاست دسترسی و اعتبار سمت سرور را در بخش Basemap:Connections پیکربندی کند. URL یا رمز در این فرم پذیرفته نمی‌شود." style={{ marginBottom: 12 }} />
      ) : null}
      {listQuery.isError ? (
        <Alert type="error" showIcon title="دریافت فهرست مدیریتی ناموفق بود" description={apiErrorMessage(listQuery.error)} style={{ marginBottom: 12 }}
          action={<Button size="small" onClick={() => { void listQuery.refetch(); }}>تلاش دوباره</Button>} />
      ) : null}

      <Card className="page-card">
        <Table<BasemapAdminListItem>
          rowKey="id"
          loading={listQuery.isLoading}
          dataSource={items}
          columns={columns}
          scroll={{ x: 1500 }}
          locale={{ emptyText: 'هنوز منبع نقشه پایه‌ای ثبت نشده است' }}
          pagination={{ pageSize: 10, hideOnSinglePage: true, showTotal: (total) => `${faNum(total)} منبع` }}
        />
        <div className="soft-text" style={{ marginTop: 10 }}>
          ویرایش منبع فعال یا غیرفعال، یک revision جدید در پیش‌نویس می‌سازد و شواهد آزمون/پیش‌نمایش قبلی را باطل می‌کند. بایگانی، حذف منطقی است؛ بازگشت به تنظیمات قبلی از طریق «ویرایش / پیش‌نویس» و انتشار مجدد انجام می‌شود.
        </div>
      </Card>

      <Modal
        open={editorOpen}
        title={editorId ? 'ویرایش نقشه پایه (ذخیره به‌صورت پیش‌نویس جدید)' : 'ایجاد نقشه پایه (پیش‌نویس)'}
        okText="ذخیره پیش‌نویس" cancelText="انصراف" width={860}
        confirmLoading={saving} onOk={() => { void submitEditor(); }} onCancel={() => { if (!saving) setEditorOpen(false); }}
        forceRender destroyOnHidden={false}
      >
        <div className="form-hint">
          اتصال از فهرست aliasهای تأییدشده سرور انتخاب می‌شود؛ URL، رمز، هدر یا query آزاد پذیرفته نمی‌شود. گستره باید با ترتیب <span dir="ltr">[minX, minY, maxX, maxY]</span> و در CRS نمایش مصوب باشد. CRS ناسازگار مانع ذخیره/انتشار است.
        </div>
        <Form form={form} layout="vertical" autoComplete="off" requiredMark className="basemap-admin-form">
          <div className="two-col">
            <Form.Item name="title" label="عنوان فارسی نقشه پایه" rules={[{ required: true, whitespace: true, message: 'عنوان فارسی الزامی است' }, { max: 200, message: 'حداکثر ۲۰۰ نویسه' }]}>
              <Input maxLength={200} placeholder="مثلاً نقشه پایه سازمانی" />
            </Form.Item>
            <Form.Item name="sortOrder" label="ترتیب نمایش" rules={[{ required: true, message: 'ترتیب نمایش را وارد کنید' }]}>
              <InputNumber min={0} max={1000000} precision={0} style={{ width: '100%' }} aria-label="ترتیب نمایش" />
            </Form.Item>
          </div>
          <div className="two-col">
            <Form.Item name="protocol" label="نوع سرویس" rules={[{ required: true, message: 'نوع سرویس را انتخاب کنید' }]}>
              <Select
                options={[{ value: 'xyz', label: 'XYZ (تصویری)' }, { value: 'wmts', label: 'WMTS 1.0.0' }]}
                onChange={(value) => {
                  const first = connections.find((c) => c.protocol === value);
                  form.setFieldsValue({ ...clearOtherProtocolFields(value), connectionKey: first?.key, layer: undefined, style: undefined, format: undefined, matrixSet: undefined, patternKey: undefined, gridKey: undefined, minZoom: undefined, maxZoom: undefined, tileSizeKey: undefined });
                }}
              />
            </Form.Item>
            <Form.Item name="connectionKey" label="اتصال تأییدشده (alias سرور)" rules={[{ required: true, message: 'اتصال را انتخاب کنید' }]}>
              <Select
                placeholder="انتخاب اتصال از فهرست مجاز"
                options={connections.filter((c) => !protocol || c.protocol === protocol).map((c) => ({ value: c.key, label: `${c.label} (${c.key}) · ${c.serviceKind === 'operational' ? 'عملیاتی با حساب سرویس' : 'سازمانی'}` }))}
                onChange={(value) => {
                  const conn = connections.find((c) => c.key === value);
                  if (conn) form.setFieldsValue({ protocol: conn.protocol, ...clearOtherProtocolFields(conn.protocol), layer: undefined, style: undefined, format: undefined, matrixSet: undefined, patternKey: undefined, gridKey: undefined, minZoom: undefined, maxZoom: undefined, tileSizeKey: undefined });
                }}
              />
            </Form.Item>
          </div>
          <div className="two-col">
            <Form.Item name="policyKey" label="سیاست دسترسی منبع" rules={[{ required: true, message: 'سیاست دسترسی را انتخاب کنید' }]}>
              <Select options={policies.map((p) => ({ value: p.key, label: `${p.title} (${p.key})` }))} />
            </Form.Item>
            <Form.Item name="attribution" label="انتساب متنی منبع" rules={[{ required: true, whitespace: true, message: 'متن انتساب الزامی است' }, { max: 500, message: 'حداکثر ۵۰۰ نویسه' }]}>
              <Input maxLength={500} placeholder="مثلاً © سازمان … / داده مصنوعی" />
            </Form.Item>
          </div>

          <div className="basemap-extent-grid">
            {['minX', 'minY', 'maxX', 'maxY'].map((label, index) => (
              <Form.Item
                key={label} name={['extent', index]} label={`گستره ${label}`}
                rules={[
                  { required: true, type: 'number', message: 'مقدار عددی متناهی الزامی است' },
                  ...((index === 2 || index === 3) ? [{
                    validator: async (_: unknown, value: unknown) => {
                      const min = form.getFieldValue(['extent', index - 2]);
                      if (typeof min === 'number' && typeof value === 'number' && value <= min) {
                        throw new Error(index === 2 ? 'maxX باید بزرگ‌تر از minX باشد' : 'maxY باید بزرگ‌تر از minY باشد');
                      }
                    },
                  }] : []),
                ]}
              >
                <InputNumber style={{ width: '100%' }} step={1000} aria-label={`گستره ${label}`} />
              </Form.Item>
            ))}
          </div>
          <div className="basemap-switch-row">
            <Form.Item name="allowCache" label="اجازه cache مشترک سروری" valuePropName="checked">
              <Switch checkedChildren="بله" unCheckedChildren="خیر" />
            </Form.Item>
            <Form.Item name="allowPrint" label="اجازه چاپ" valuePropName="checked">
              <Switch checkedChildren="بله" unCheckedChildren="خیر" />
            </Form.Item>
            <div className="soft-text">cache مؤثر فقط وقتی فعال می‌شود که هم این گزینه روشن باشد و هم سیاست دسترسی منبع اجازه cache مشترک بدهد؛ پیش‌نمایش هیچ‌گاه در cache مشترک ذخیره نمی‌شود.</div>
          </div>

          <div className="basemap-protocol-box">
            <div className="basemap-protocol-head">
              <strong>پیکربندی پروتکل از metadata سرور</strong>
              {connectionKey ? (
                <Button size="small" icon={<ReloadOutlined />} loading={discoveryLoading} onClick={() => { setDiscoveryTick((t) => t + 1); }}>کشف مجدد گزینه‌ها</Button>
              ) : null}
            </div>
            {!connectionKey ? <div className="soft-text">ابتدا اتصال مجاز را انتخاب کنید.</div> : null}
            {discoveryLoading ? <div className="center-pad"><Spin size="small" /> در حال کشف گزینه‌های مجاز…</div> : null}
            {discoveryError ? <Alert type="error" showIcon title="کشف گزینه‌ها ناموفق بود" description={discoveryError} /> : null}

            {discovery?.protocol === 'xyz' && !discoveryLoading ? (
              <>
                <div className="two-col">
                  <Form.Item name="patternKey" label="الگوی نام‌گذاری‌شده XYZ" rules={[{ required: true, message: 'الگوی XYZ را انتخاب کنید' }]}>
                    <Select options={(discovery.patterns ?? []).map((p: any) => ({ value: p.key, label: `${p.title} (${p.format})` }))} />
                  </Form.Item>
                  <Form.Item name="gridKey" label="Grid نام‌گذاری‌شده" rules={[{ required: true, message: 'grid را انتخاب کنید' }]}>
                    <Select
                      options={(discovery.grids ?? []).map((g: any) => ({ value: g.key, label: `${g.title} · ${g.crs} · z${g.minZoom}..${g.maxZoom}${g.tms ? ' · TMS' : ''}` }))}
                      onChange={(value) => {
                        const g = (discovery.grids ?? []).find((item: any) => item.key === value);
                        if (g) form.setFieldsValue({ gridKey: value, minZoom: g.minZoom, maxZoom: g.maxZoom, tileSizeKey: `${g.tileSizes[0][0]}x${g.tileSizes[0][1]}`, patternKey: form.getFieldValue('patternKey') ?? discovery.patterns?.[0]?.key });
                      }}
                    />
                  </Form.Item>
                </div>
                {selectedGrid ? (
                  <>
                    <div className="basemap-three-col">
                      <Form.Item name="minZoom" label="حداقل zoom" rules={[{ required: true, message: 'حداقل zoom را وارد کنید' }]}>
                        <InputNumber min={selectedGrid.minZoom} max={selectedGrid.maxZoom} precision={0} style={{ width: '100%' }} />
                      </Form.Item>
                      <Form.Item name="maxZoom" label="حداکثر zoom" rules={[{ required: true, message: 'حداکثر zoom را وارد کنید' }]}>
                        <InputNumber min={selectedGrid.minZoom} max={selectedGrid.maxZoom} precision={0} style={{ width: '100%' }} />
                      </Form.Item>
                      <Form.Item name="tileSizeKey" label="اندازه کاشی" rules={[{ required: true, message: 'اندازه کاشی را انتخاب کنید' }]}>
                        <Select options={selectedGrid.tileSizes.map((s: number[]) => ({ value: `${s[0]}x${s[1]}`, label: `${faNum(s[0])}×${faNum(s[1])}` }))} />
                      </Form.Item>
                    </div>
                    <div className="soft-text">
                      CRS: <span dir="ltr">{selectedGrid.crs}</span> · {selectedGrid.tms ? 'قرارداد TMS تأییدشده؛ نگاشت ردیف فقط در آداپتور سرور انجام می‌شود.' : 'مبدأ بالا-چپ؛ نگاشت سطح محلی به z واقعی در آداپتور سرور انجام می‌شود.'}
                    </div>
                  </>
                ) : null}
              </>
            ) : null}

            {discovery?.protocol === 'wmts' && !discoveryLoading ? (
              <>
                <div className="two-col">
                  <Form.Item name="layer" label="لایه (از capabilities معتبر)" rules={[{ required: true, message: 'لایه را انتخاب کنید' }]}>
                    <Select
                      options={(discovery.layers ?? []).map((l: any) => ({ value: l.identifier, label: `${l.title} (${l.identifier})` }))}
                      onChange={(value) => {
                        const layer = (discovery.layers ?? []).find((l: any) => l.identifier === value);
                        if (!layer) return;
                        const style = (layer.styles.find((s: any) => s.isDefault) ?? layer.styles[0])?.identifier;
                        const format = layer.formats.includes('image/png') ? 'image/png' : layer.formats[0];
                        form.setFieldsValue({ layer: value, style, format, matrixSet: layer.matrixSets[0]?.identifier });
                      }}
                    />
                  </Form.Item>
                  <Form.Item name="style" label="Style" rules={[{ required: true, message: 'style را انتخاب کنید' }]}>
                    <Select disabled={!selectedLayer} options={(selectedLayer?.styles ?? []).map((s: any) => ({ value: s.identifier, label: `${s.title} (${s.identifier})${s.isDefault ? ' · پیش‌فرض' : ''}` }))} />
                  </Form.Item>
                </div>
                <div className="two-col">
                  <Form.Item name="format" label="Format تصویری" rules={[{ required: true, message: 'format را انتخاب کنید' }]}>
                    <Select disabled={!selectedLayer} options={(selectedLayer?.formats ?? []).map((f: string) => ({ value: f, label: f }))} />
                  </Form.Item>
                  <Form.Item name="matrixSet" label="TileMatrixSet" rules={[{ required: true, message: 'matrixSet را انتخاب کنید' }]}>
                    <Select
                      disabled={!selectedLayer}
                      options={(selectedLayer?.matrixSets ?? []).map((m: any) => ({ value: m.identifier, label: `${m.identifier} · ${m.crs} · ${faNum(m.levels.length)} سطح` }))}
                      onChange={(value) => form.setFieldsValue({ matrixSet: value })}
                    />
                  </Form.Item>
                </div>
                {selectedMatrixSet ? (
                  <div className="soft-text">
                    Grid از capabilities ساخته می‌شود: {faNum(selectedMatrixSet.levels.length)} سطح، از resolution {faNum(Math.round(selectedMatrixSet.levels[0].resolution))} تا {faNum(Math.round(selectedMatrixSet.levels[selectedMatrixSet.levels.length - 1].resolution))}؛ محدودیت‌های TileMatrixSetLimits و شناسه رشته‌ای TileMatrix در سرور حفظ می‌شوند.
                  </div>
                ) : null}
              </>
            ) : null}
          </div>
        </Form>
      </Modal>

      <BasemapPreviewModal
        open={previewOpen}
        detail={detail}
        onClose={() => setPreviewOpen(false)}
        onConfirmed={async () => {
          if (detail) await loadDetail(detail.id);
          await refreshLists();
        }}
      />
    </div>
  );
}

function defaultForm(connections: BasemapConnectionsResponse['items'], policies: BasemapConnectionsResponse['policies']) {
  const first = connections[0];
  return {
    title: '', sortOrder: 10, protocol: first?.protocol, connectionKey: first?.key,
    policyKey: policies.find((p) => p.key === 'standard')?.key ?? policies[0]?.key,
    attribution: '', allowCache: true, allowPrint: true, extent: [...WORLD_EXTENT],
    ...clearOtherProtocolFields(first?.protocol),
  };
}

function revisionToForm(revision: BasemapRevisionAdmin) {
  const options = revision.options ?? {};
  const tileSize = Array.isArray(options.tileSize) ? options.tileSize : null;
  return {
    title: revision.title, sortOrder: revision.sortOrder, protocol: revision.protocol, connectionKey: revision.connectionKey,
    policyKey: revision.policyKey, attribution: revision.attribution, allowCache: revision.allowCache, allowPrint: revision.allowPrint,
    extent: [...revision.extent],
    patternKey: options.patternKey, gridKey: options.gridKey, minZoom: options.minZoom, maxZoom: options.maxZoom,
    tileSizeKey: tileSize && tileSize.length === 2 ? `${tileSize[0]}x${tileSize[1]}` : undefined,
    layer: options.layer, style: options.style, format: options.format, matrixSet: options.matrixSet,
  };
}
