import { useEffect, useMemo, useRef, useState } from 'react';
import { Alert, Button, Modal, Space, Spin, Tag, message } from 'antd';
import { CheckCircleOutlined, ReloadOutlined } from '@ant-design/icons';
import OlMap from 'ol/Map';
import View from 'ol/View';
import { api, ApiError } from '../api';
import { createBasemapTileLayer } from './basemapTiles';
import type { BasemapCatalogItem, BasemapAdminDetail } from '../types';
import { apiErrorMessage, faNum, formatJalali, showApiError } from '../utils';

interface Props {
  open: boolean;
  detail: BasemapAdminDetail | null;
  onClose: () => void;
  onConfirmed: () => void | Promise<void>;
}

export default function BasemapPreviewModal({ open, detail, onClose, onConfirmed }: Props) {
  const mapElRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<OlMap | null>(null);
  const [receipt, setReceipt] = useState<string | null>(null);
  const [previewError, setPreviewError] = useState<string | null>(null);
  const [previewLoaded, setPreviewLoaded] = useState(false);
  const [retryTick, setRetryTick] = useState(0);
  const [confirming, setConfirming] = useState(false);
  const [confirmError, setConfirmError] = useState<string | null>(null);

  const draft = detail?.draft ?? null;
  const revision = draft?.revision ?? null;
  const previewItem = useMemo<BasemapCatalogItem | null>(() => {
    if (!detail || !revision) return null;
    return {
      id: detail.id, revision: revision.revision, title: revision.title, sortOrder: revision.sortOrder,
      protocol: revision.protocol, crs: revision.crs, extent: revision.extent, levels: revision.grid.levels,
      attribution: revision.attribution, allowPrint: revision.allowPrint,
    };
  }, [detail, revision]);

  useEffect(() => {
    if (!open) {
      setReceipt(null);
      setConfirmError(null);
      return;
    }
    setReceipt(null);
    setPreviewError(null);
    setPreviewLoaded(false);
    setConfirmError(null);
  }, [open, detail?.id, revision?.revision, revision?.fingerprint]);

  useEffect(() => {
    if (!open || !detail || !revision || !previewItem) return;
    const el = mapElRef.current;
    if (!el) return;
    const extent = revision.extent as [number, number, number, number];
    const view = new View({ center: [(extent[0] + extent[2]) / 2, (extent[1] + extent[3]) / 2], zoom: 0 });
    const map = new OlMap({ target: el, layers: [], view });
    mapRef.current = map;
    map.getView().fit(extent, { padding: [24, 24, 24, 24], duration: 0 });
    const { layer, handle } = createBasemapTileLayer(previewItem, {
      onReceipt: (value) => setReceipt(value),
      onTileLoad: () => setPreviewLoaded(true),
      onTileError: (status) => setPreviewError(status ? `دریافت تصویر پیش‌نمایش ناموفق بود (کد ${faNum(status)}).` : 'دریافت تصویر پیش‌نمایش ناموفق بود.'),
      onUnauthorized: () => { window.location.replace('/login?reason=session-ended'); },
    }, (level, x, y) => `/api/webgis/v1/admin/basemaps/${detail.id}/preview/${revision.revision}/${level}/${x}/${y}`);
    map.addLayer(layer);
    return () => {
      handle.dispose();
      map.setTarget(undefined);
      if (mapRef.current === map) mapRef.current = null;
    };
  }, [open, detail?.id, revision?.revision, revision?.fingerprint, previewItem, retryTick]);

  const confirm = async () => {
    if (!detail || !revision || !receipt) return;
    setConfirming(true);
    setConfirmError(null);
    try {
      await api(`/api/webgis/v1/admin/basemaps/${detail.id}/confirm-preview`, {
        method: 'POST',
        headers: { 'If-Match': detail.etag },
        body: { revision: revision.revision, previewReceipt: receipt },
      });
      message.success('پیش‌نمایش برای همین تنظیمات تأیید شد');
      await onConfirmed();
      onClose();
    } catch (error) {
      if (error instanceof ApiError && error.status === 412) {
        setConfirmError('نسخه منبع تغییر کرده است؛ پنجره را ببندید و اطلاعات را تازه‌سازی کنید.');
      } else {
        setConfirmError(apiErrorMessage(error, 'تأیید پیش‌نمایش ناموفق بود'));
        showApiError(error);
      }
    } finally {
      setConfirming(false);
    }
  };

  return (
    <Modal
      open={open}
      onCancel={() => { if (!confirming) onClose(); }}
      width={900}
      title={revision ? `پیش‌نمایش «${revision.title}» — بازنگری ${faNum(revision.revision)}` : 'پیش‌نمایش نقشه پایه'}
      footer={[
        <Button key="close" onClick={onClose} disabled={confirming}>بستن</Button>,
        <Button key="confirm" type="primary" icon={<CheckCircleOutlined />} loading={confirming} disabled={!receipt || !!previewError} onClick={() => { void confirm(); }}>
          تأیید پیش‌نمایش
        </Button>,
      ]}
      destroyOnHidden
    >
      {!draft || !revision ? (
        <Alert type="info" showIcon title="پیش‌نویس قابل پیش‌نمایشی وجود ندارد" />
      ) : (
        <>
          <div className="form-hint">
            این نقشه در یک نمونه مستقل و فقط با کاشی‌های پیش‌نمایش همین پیش‌نویس نمایش داده می‌شود؛ روی نقشه زنده، پروفایل مدیر یا cache مشترک اثری ندارد.
            {detail?.state === 'active' ? <strong> نسخه منتشرشده فعلی تا زمان انتشار موفق دست‌نخورده می‌ماند.</strong> : null}
          </div>
          <div className="basemap-preview-meta">
            <Space size={8} wrap>
              <Tag color="blue">{revision.protocol.toUpperCase()}</Tag>
              <Tag>{revision.crs}</Tag>
              <Tag>{faNum(revision.grid.levels.length)} سطح</Tag>
              <Tag color={detail?.state === 'active' ? 'green' : 'default'}>وضعیت منبع: {detail?.state}</Tag>
            </Space>
            <span className="soft-text">fingerprint: <span dir="ltr">{revision.fingerprint.slice(0, 16)}…</span></span>
          </div>
          <div className="basemap-preview-map-wrap">
            <div ref={mapElRef} className="basemap-preview-map" role="application" aria-label="نقشه پیش‌نمایش مستقل" />
            {!previewLoaded && !previewError ? <div className="basemap-preview-loading"><Spin /> در حال دریافت کاشی نمونه…</div> : null}
            {previewError ? (
              <div className="basemap-preview-error">
                <Alert type="warning" showIcon title="پیش‌نمایش در دسترس نیست" description={previewError}
                  action={<Button size="small" icon={<ReloadOutlined />} onClick={() => setRetryTick((t) => t + 1)}>تلاش دوباره</Button>} />
              </div>
            ) : null}
          </div>
          <div className="basemap-preview-status">
            {receipt ? <Tag color="green">تصویر معتبر دریافت شد؛ رسید تأیید آماده است</Tag> : <Tag color="gold">در انتظار دریافت رسید تصویر معتبر</Tag>}
            {draft.lastPreview?.fingerprint === revision.fingerprint ? (
              <span className="soft-text">این تنظیمات قبلاً تأیید شده است — {formatJalali(draft.lastPreview.confirmedAtUtc)}</span>
            ) : null}
          </div>
          {confirmError ? <Alert type="error" showIcon title="تأیید پیش‌نمایش ناموفق بود" description={confirmError} style={{ marginTop: 10 }} /> : null}
        </>
      )}
    </Modal>
  );
}
