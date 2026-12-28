import { Alert, Button, Drawer, Empty, Radio, Spin, Tag } from 'antd';
import { GlobalOutlined, PictureOutlined, ReloadOutlined, WarningOutlined } from '@ant-design/icons';
import type { BasemapCatalogItem } from '../types';
import { faNum } from '../utils';

const NONE = '__none__';

interface Props {
  open: boolean;
  onClose: () => void;
  items: BasemapCatalogItem[];
  selectedId: string | null;
  loading: boolean;
  catalogError?: string | null;
  onRetryCatalog?: () => void;
  notice?: string | null;
  outsideExtent?: boolean;
  outsideLevel?: boolean;
  onSelect: (id: string | null) => void;
  onGoToExtent?: () => void;
}

export default function BasemapSelector({
  open, onClose, items, selectedId, loading, catalogError, onRetryCatalog, notice,
  outsideExtent, outsideLevel, onSelect, onGoToExtent,
}: Props) {
  const selected = items.find((item) => item.id === selectedId) ?? null;

  return (
    <Drawer
      open={open}
      onClose={onClose}
      title="نقشه پایه"
      placement="right"
      width={392}
      keyboard
      className="basemap-drawer"
      aria-label="انتخاب نقشه پایه"
    >
      <div className="basemap-panel">
        <div className="basemap-panel-hint">
          حداکثر یک پس‌زمینه تصویری فقط‌خواندنی زیر لایه‌های عملیاتی نمایش داده می‌شود. تغییر آن داده، ویرایش، انتخاب یا نسخه نقشه را تغییر نمی‌دهد.
        </div>

        {notice ? <Alert type="warning" showIcon icon={<WarningOutlined />} title={notice} className="basemap-panel-alert" /> : null}

        {catalogError ? (
          <Alert
            type="warning" showIcon title="به‌روزرسانی فهرست نقشه‌های پایه ناموفق بود"
            description={items.length > 0 ? 'آخرین فهرست مجاز نمایش داده می‌شود.' : catalogError}
            action={onRetryCatalog ? <Button size="small" icon={<ReloadOutlined />} onClick={onRetryCatalog}>تلاش دوباره</Button> : undefined}
            className="basemap-panel-alert"
          />
        ) : null}

        {loading ? (
          <div className="basemap-panel-loading"><Spin /> <span>در حال بارگذاری فهرست نقشه‌های پایه…</span></div>
        ) : (
          <Radio.Group
            className="basemap-radio-group"
            value={selectedId ?? NONE}
            onChange={(event) => onSelect(event.target.value === NONE ? null : String(event.target.value))}
            aria-label="انتخاب نقشه پایه"
          >
            <div className="basemap-card-list">
              <Radio value={NONE} className={`basemap-radio-card${selectedId === null ? ' basemap-radio-card--selected' : ''}`}>
                <span className="basemap-card-body">
                  <span className="basemap-card-icon basemap-card-icon--none" aria-hidden="true"><GlobalOutlined /></span>
                  <span className="basemap-card-text">
                    <span className="basemap-card-title">بدون پس‌زمینه</span>
                    <span className="basemap-card-desc">نقشه با زمینه خالی و بدون هیچ درخواست کاشی نمایش داده می‌شود.</span>
                  </span>
                  {selectedId === null ? <Tag color="green">انتخاب‌شده</Tag> : null}
                </span>
              </Radio>

              {items.map((item) => {
                const tileSize = item.levels[0]?.tileSize ?? [256, 256];
                const isSelected = selectedId === item.id;
                return (
                  <Radio key={item.id} value={item.id} className={`basemap-radio-card${isSelected ? ' basemap-radio-card--selected' : ''}`}>
                    <span className="basemap-card-body">
                      <span className="basemap-card-icon" aria-hidden="true"><PictureOutlined /></span>
                      <span className="basemap-card-text">
                        <span className="basemap-card-title">{item.title}</span>
                        <span className="basemap-card-desc">
                          {item.protocol.toUpperCase()} · {item.crs} · {faNum(item.levels.length)} سطح · کاشی {faNum(tileSize[0])}×{faNum(tileSize[1])}
                        </span>
                        <span className="basemap-card-meta">
                          محدوده: {item.extent.map((v) => faNum(Math.round(v))).join(' ، ')}
                        </span>
                      </span>
                      {isSelected ? <Tag color="green">انتخاب‌شده</Tag> : null}
                    </span>
                  </Radio>
                );
              })}
            </div>
          </Radio.Group>
        )}

        {!loading && items.length === 0 && !catalogError ? (
          <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="هنوز نقشه پایه فعالی برای نمایش وجود ندارد؛ می‌توانید «بدون پس‌زمینه» را انتخاب کنید." className="basemap-empty" />
        ) : null}

        {selected && outsideExtent ? (
          <Alert
            type="info" showIcon title="خارج از محدوده منبع"
            description="نمای فعلی نقشه با گستره این منبع هم‌پوشانی ندارد؛ برای این ناحیه درخواست کاشی ارسال نمی‌شود و نمای نقشه به‌صورت خودکار تغییر نمی‌کند."
            action={onGoToExtent ? <Button size="small" onClick={onGoToExtent}>رفتن به محدوده منبع</Button> : undefined}
          />
        ) : null}
        {selected && !outsideExtent && outsideLevel ? (
          <Alert
            type="info" showIcon title="خارج از بازه سطوح مجاز"
            description="سطح بزرگ‌نمایی فعلی خارج از resolutionهای مجاز این منبع است؛ کاشی جدیدی درخواست نمی‌شود و زوم به‌صورت خودکار تغییر نمی‌کند."
            action={onGoToExtent ? <Button size="small" onClick={onGoToExtent}>رفتن به محدوده منبع</Button> : undefined}
          />
        ) : null}

        <div className="basemap-panel-foot">
          تغییر نقشه پایه فقط لایه تصویری زیرین را عوض می‌کند؛ لایه‌های عملیاتی، انتخاب‌ها، ترسیم نیمه‌تمام و نسخه فعال حفظ می‌شوند. برای بستن، Esc را بزنید.
        </div>
      </div>
    </Drawer>
  );
}
