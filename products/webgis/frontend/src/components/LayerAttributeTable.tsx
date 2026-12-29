import { useEffect, useMemo, useState } from 'react';
import { Button, Empty, Input, Popover, Select, Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { ClearOutlined, DeleteOutlined, FilterOutlined, PlusOutlined, TableOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import type { EntityType, FieldType, GeoFeature, LayerDef } from '../types';
import {
  columnValue, compareColumnValues, distinctTableValues, filterTableRows, groupTableRows, isTableGroupRow, operatorsForColumn,
  type ColumnFilter, type TableColumnMeta, type TableFilterOperator,
} from '../searchLogic';

type AttributeRow = {
  __id: string;
  __featureId: string;
  attrs: Record<string, any>;
  [key: string]: any;
};
type TableNode = AttributeRow | import('../searchLogic').TableGroupRow<AttributeRow>;
type FilterDraft = { id: string; key: string; operator: TableFilterOperator; value: string };
type ColumnDef = TableColumnMeta & { width: number; builtin?: boolean };

interface Props {
  layers: LayerDef[];
  selectedLayerId: string | null;
  onLayerChange: (layerId: string) => void;
  features: GeoFeature[];
  typeById: Map<string, EntityType>;
  language: 'fa' | 'en';
  onFeatureClick?: (featureId: string) => void;
}

function inferType(value: unknown): FieldType {
  if (typeof value === 'number') return Number.isInteger(value) ? 'integer' : 'decimal';
  if (typeof value === 'boolean') return 'boolean';
  return 'string';
}

function formatCellValue(meta: ColumnDef, raw: unknown, language: 'fa' | 'en', yes: string, no: string): string {
  if (raw === null || raw === undefined || (typeof raw === 'string' && raw.trim() === '')) return '—';
  if (meta.type === 'boolean') return raw === true || raw === 'true' ? yes : no;
  if (meta.type === 'enum') return meta.enumValues?.find((v) => v.code === String(raw))?.title ?? String(raw);
  if (meta.type === 'integer' || meta.type === 'decimal') {
    const n = Number(raw);
    if (Number.isFinite(n)) return n.toLocaleString(language === 'fa' ? 'fa-IR' : 'en-US', { maximumFractionDigits: 6 });
  }
  if (typeof raw === 'object') return JSON.stringify(raw);
  return String(raw);
}

export default function LayerAttributeTable({ layers, selectedLayerId, onLayerChange, features, typeById, language, onFeatureClick }: Props) {
  const { t } = useTranslation();
  const layer = layers.find((l) => l.id === selectedLayerId) ?? null;
  const type = layer ? typeById.get(layer.typeId) : undefined;

  const rows = useMemo<AttributeRow[]>(() => {
    if (!layer) return [];
    const layerTitle = layer.title;
    return features.filter((f) => f.properties.layerId === layer.id).map((f) => ({
      __id: f.id, __featureId: f.id, attrs: { ...(f.properties.attrs ?? {}) },
      businessCode: f.properties.businessCode ?? '',
      areaTitle: f.properties.areaTitle ?? '',
      areaCode: f.properties.areaCode ?? '',
      typeTitle: type?.title ?? f.properties.typeCode ?? '',
      typeCode: f.properties.typeCode ?? '',
      layerTitle, layerCode: f.properties.layerCode ?? layer.code,
      state: f.properties.state ?? '', revision: f.properties.revision ?? 0,
      geometry: f.geometry ? JSON.stringify(f.geometry) : '',
    }));
  }, [features, layer, type]);

  const columns = useMemo<ColumnDef[]>(() => {
    if (!layer) return [];
    const defs: ColumnDef[] = [
      { key: 'businessCode', title: t('common.code'), type: 'string', width: 150, builtin: true },
      { key: 'areaTitle', title: t('common.area'), type: 'string', width: 160, builtin: true },
      { key: 'areaCode', title: t('map.attributeTable.areaCode'), type: 'string', width: 95, builtin: true },
      { key: 'typeTitle', title: t('common.type'), type: 'string', width: 140, builtin: true },
      { key: 'typeCode', title: t('map.attributeTable.typeCode'), type: 'string', width: 110, builtin: true },
      { key: 'layerTitle', title: t('common.layer'), type: 'string', width: 160, builtin: true },
      { key: 'layerCode', title: t('map.attributeTable.layerCode'), type: 'string', width: 110, builtin: true },
      { key: 'state', title: t('common.status'), type: 'string', width: 90, builtin: true },
      { key: 'revision', title: t('map.attributeTable.revision'), type: 'integer', width: 90, builtin: true },
    ];
    const schemaFields = type?.schema?.fields ?? [];
    for (const field of schemaFields) {
      defs.push({
        key: `field:${field.key}`, valueKey: field.key, title: `${field.title}${field.unit ? ` (${field.unit})` : ''}`,
        type: field.type, enumValues: field.enumValues ?? undefined, width: 160,
      });
    }
    const known = new Set(schemaFields.map((f) => f.key));
    const seenExtra = new Set<string>();
    for (const row of rows) {
      for (const [key, value] of Object.entries(row.attrs ?? {})) {
        if (known.has(key) || seenExtra.has(key)) continue;
        seenExtra.add(key);
        defs.push({ key: `extra:${key}`, valueKey: key, title: key, type: inferType(value), width: 150 });
      }
    }
    defs.push({ key: 'geometry', title: t('map.attributeTable.geometry'), type: 'string', width: 280, builtin: true });
    return defs;
  }, [layer, type, rows, t]);

  const [filters, setFilters] = useState<FilterDraft[]>([]);
  const [filterOpen, setFilterOpen] = useState(false);
  const [groupBy, setGroupBy] = useState<string[]>([]);
  const [sortKey, setSortKey] = useState<string | null>(null);
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('asc');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(10);

  useEffect(() => { setPage(1); }, [selectedLayerId, filters, groupBy, sortKey, sortDir]);

  const filteredRows = useMemo(() => {
    const simpleFilters: ColumnFilter[] = filters.map(({ key, operator, value }) => ({ key, operator, value }));
    return filterTableRows(rows, simpleFilters, columns);
  }, [rows, filters, columns]);

  const sortedRows = useMemo(() => {
    if (!sortKey) return filteredRows;
    const meta = columns.find((column) => column.key === sortKey);
    if (!meta) return filteredRows;
    const copy = [...filteredRows];
    copy.sort((a, b) => {
      const cmp = compareColumnValues(meta, columnValue(a, meta.valueKey ?? meta.key), columnValue(b, meta.valueKey ?? meta.key));
      return sortDir === 'asc' ? cmp : -cmp;
    });
    return copy;
  }, [filteredRows, columns, sortKey, sortDir]);

  const groupedData = useMemo<TableNode[]>(() => {
    if (!layer || groupBy.length === 0) return sortedRows;
    return groupTableRows(sortedRows, groupBy, columns) as TableNode[];
  }, [sortedRows, groupBy, columns, layer]);

  const numberText = (value: number) => language === 'fa' ? value.toLocaleString('fa-IR') : String(value);
  const displayTitle = (meta: ColumnDef) => meta.title;
  const operatorLabel = (op: TableFilterOperator) => t(`map.attributeTable.op_${op}`);

  const addFilter = () => {
    const first = columns[0];
    if (!first) return;
    setFilters((prev) => [...prev, { id: `filter-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`, key: first.key, operator: operatorsForColumn(first.type)[0], value: '' }]);
  };
  const updateFilter = (id: string, patch: Partial<FilterDraft>) => setFilters((prev) => prev.map((f) => f.id === id ? { ...f, ...patch } : f));
  const changeFilterColumn = (id: string, key: string) => {
    const meta = columns.find((c) => c.key === key);
    updateFilter(id, { key, operator: operatorsForColumn(meta?.type ?? 'string')[0], value: '' });
  };
  const resetTable = () => { setFilters([]); setGroupBy([]); setSortKey(null); setSortDir('asc'); setFilterOpen(false); };

  const filterContent = (
    <div className="table-filter-popover">
      <div className="table-filter-head">
        <strong><FilterOutlined /> {t('map.attributeTable.filters')}</strong>
        <Button size="small" icon={<PlusOutlined />} onClick={addFilter}>{t('map.attributeTable.addFilter')}</Button>
      </div>
      {filters.length === 0 ? <div className="panel-note table-filter-empty">{t('map.attributeTable.noFilters')}</div> : filters.map((filter) => {
        const meta = columns.find((column) => column.key === filter.key) ?? columns[0];
        if (!meta) return null;
        const operators = operatorsForColumn(meta.type);
        const needsValue = filter.operator !== 'isEmpty' && filter.operator !== 'isNotEmpty';
        const distinct = (meta.type === 'enum' || meta.type === 'boolean') ? distinctTableValues(rows, meta) : [];
        const options = meta.type === 'boolean'
          ? [{ value: 'true', label: t('common.yes') }, { value: 'false', label: t('common.no') }]
          : distinct.map((item) => ({ value: item.value, label: `${item.label} (${numberText(item.count)})` }));
        return (
          <div className="table-filter-row" key={filter.id}>
            <Select size="small" value={filter.key} options={columns.map((c) => ({ value: c.key, label: displayTitle(c) }))} onChange={(v) => changeFilterColumn(filter.id, String(v))} aria-label={t('map.attributeTable.column')} showSearch optionFilterProp="label" />
            <Select size="small" value={filter.operator} options={operators.map((op) => ({ value: op, label: operatorLabel(op) }))} onChange={(v) => updateFilter(filter.id, { operator: v as TableFilterOperator, value: '' })} aria-label={t('common.operator')} />
            {needsValue ? ((meta.type === 'enum' || meta.type === 'boolean') ? (
              <Select size="small" allowClear showSearch optionFilterProp="label" value={filter.value || undefined} placeholder={t('common.value')} options={options} onChange={(v) => updateFilter(filter.id, { value: v == null ? '' : String(v) })} aria-label={t('common.value')} />
            ) : (
              <Input size="small" value={filter.value} placeholder={t('common.value')} onChange={(e) => updateFilter(filter.id, { value: e.target.value })} aria-label={t('common.value')} />
            )) : <span className="table-filter-no-value">—</span>}
            <Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label={t('map.attributeTable.removeFilter')} onClick={() => setFilters((prev) => prev.filter((f) => f.id !== filter.id))} />
          </div>
        );
      })}
      <div className="table-filter-foot">
        <Button size="small" onClick={() => setFilters([])} disabled={filters.length === 0}>{t('map.attributeTable.clearFilters')}</Button>
        <Button size="small" type="primary" onClick={() => setFilterOpen(false)}>{t('map.attributeTable.done')}</Button>
      </div>
    </div>
  );

  const tableColumns: ColumnsType<TableNode> = columns.map((meta, index) => ({
    key: meta.key, dataIndex: meta.key, title: <span>{displayTitle(meta)}{filters.some((f) => f.key === meta.key) ? <FilterOutlined className="column-filtered-mark" /> : null}</span>,
    width: meta.width, sorter: true, sortDirections: ['ascend', 'descend'], showSorterTooltip: false,
    sortOrder: sortKey === meta.key ? (sortDir === 'asc' ? 'ascend' : 'descend') : null,
    render: (_value: unknown, row: TableNode) => {
      if (isTableGroupRow(row)) {
        if (index !== 0) return null;
        return <span className="attribute-group-cell"><Tag color="cyan">{row.fieldTitle}</Tag><strong>{row.valueLabel}</strong><span className="attribute-group-count">({numberText(row.count)})</span></span>;
      }
      const raw = columnValue(row, meta.valueKey ?? meta.key);
      const text = formatCellValue(meta, raw, language, t('common.yes'), t('common.no'));
      return <span className="attribute-cell-value" dir={meta.type === 'integer' || meta.type === 'decimal' || ['businessCode', 'areaCode', 'typeCode', 'layerCode', 'geometry'].includes(meta.key) ? 'ltr' : 'auto'} title={text}>{text}</span>;
    },
  }));

  return (
    <div className="attribute-table-component">
      <div className="attribute-table-toolbar">
        <TableOutlined className="attribute-table-icon" />
        <Select
          size="small" className="attribute-layer-select" value={selectedLayerId ?? undefined} aria-label={t('map.attributeTable.layer')}
          options={layers.map((l) => ({ value: l.id, label: l.title }))} onChange={(v) => { resetTable(); onLayerChange(String(v)); }} showSearch optionFilterProp="label"
        />
        <span className="dock-sep" />
        <span className="dock-label">{t('map.attributeTable.groupBy')}</span>
        <Select
          mode="multiple" size="small" allowClear maxTagCount="responsive" className="attribute-group-select" value={groupBy}
          placeholder={t('map.attributeTable.groupPlaceholder')} options={columns.map((c) => ({ value: c.key, label: displayTitle(c) }))}
          onChange={(v) => setGroupBy(v.map(String))} aria-label={t('map.attributeTable.groupBy')} showSearch optionFilterProp="label"
        />
        <Popover content={filterContent} open={filterOpen} onOpenChange={(open) => { if (open && filters.length === 0) addFilter(); setFilterOpen(open); }} trigger="click" placement="top" arrow={false}>
          <Button size="small" icon={<FilterOutlined />} type={filters.length > 0 ? 'primary' : 'default'} ghost={filters.length > 0}>{t('map.attributeTable.filters')}{filters.length > 0 ? ` (${numberText(filters.length)})` : ''}</Button>
        </Popover>
        <Button size="small" icon={<ClearOutlined />} onClick={resetTable} disabled={filters.length === 0 && groupBy.length === 0 && !sortKey}>{t('map.attributeTable.reset')}</Button>
        <span className="attribute-table-count">{t('map.attributeTable.total', { count: numberText(rows.length) })} · {t('map.attributeTable.shown', { count: numberText(filteredRows.length) })}</span>
        <span className="attribute-table-sort-hint">{t('map.attributeTable.sortHint')}</span>
      </div>
      {!layer ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('map.attributeTable.pickLayer')} /> : (
        <div className="attribute-table-grid">
          <Table<TableNode>
            key={`${layer.id}-${groupBy.join('|') || 'flat'}`}
            size="small" bordered rowKey={(row) => isTableGroupRow(row) ? row.key : row.__id}
            columns={tableColumns} dataSource={groupedData}
            pagination={{
              current: page, pageSize, showSizeChanger: true, pageSizeOptions: [10, 20, 50, 100],
              showTotal: (total, range) => `${numberText(range[0])}–${numberText(range[1])} / ${numberText(total)}`,
              onChange: (nextPage, nextSize) => { setPageSize(nextSize); setPage(nextSize === pageSize ? nextPage : 1); },
            }}
            scroll={{ x: Math.max(980, columns.reduce((sum, c) => sum + c.width, 0)), y: 190 }}
            locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('map.attributeTable.noRows')} /> }}
            rowClassName={(row) => isTableGroupRow(row) ? 'attribute-group-row' : 'attribute-data-row'}
            expandable={{ defaultExpandAllRows: true }}
            onRow={(row) => isTableGroupRow(row) || !onFeatureClick ? {} : { onClick: () => onFeatureClick(row.__featureId) }}
            onChange={(_pagination, _filters, sorter, extra) => {
              if (extra.action !== 'sort') return;
              const single = Array.isArray(sorter) ? sorter[0] : sorter;
              const key = single?.columnKey ?? single?.field;
              if (!single?.order || key == null) { setSortKey(null); return; }
              setSortKey(String(key));
              setSortDir(single.order === 'descend' ? 'desc' : 'asc');
            }}
          />
        </div>
      )}
    </div>
  );
}
