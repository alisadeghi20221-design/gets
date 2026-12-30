import { useMemo, useState } from 'react';
import { Button, Card, Drawer, Empty, Form, Input, Modal, Select, Space, Tag, Tree, message } from 'antd';
import type { DataNode } from 'antd/es/tree';
import { ApartmentOutlined, DeleteOutlined, EditOutlined, EyeOutlined, FileTextOutlined, PlusOutlined, ReloadOutlined } from '@ant-design/icons';
import { newId, usePmStore, type TreeItem } from '../../workspace/pmStore';
import { StatusTag, formatJalali } from '../../workspace/ui';
import { sendMapCommand } from '../../workspace/mapBus';

interface Props { variant: 'network' | 'defect' }

export default function TreeStructureModule({ variant }: Props) {
  const collection = variant === 'network' ? 'treeNodes' : 'defectTreeNodes';
  const items: TreeItem[] = usePmStore((s) => (s as any)[collection]);
  const { addItem, updateItem, removeItem, addLog, documents } = usePmStore();
  const [selectedId, setSelectedId] = useState<string | null>(variant === 'network' ? 'net-root' : 'dt-line');
  const [expandedKeys, setExpandedKeys] = useState<string[]>(variant === 'network' ? ['net-root', 'node-area-0', 'node-line-0-0'] : ['dt-line', 'dt-post']);
  const [search, setSearch] = useState('');
  const [edit, setEdit] = useState<{ open: boolean; record?: TreeItem; parentId?: string | null }>({ open: false });
  const [docsOpen, setDocsOpen] = useState(false);
  const [form] = Form.useForm();
  const selected = items.find((i) => i.id === selectedId) ?? null;
  const childrenOf = (pid: string | null) => items.filter((i) => i.parentId === pid);

  const treeData = useMemo<DataNode[]>(() => {
    const build = (parentId: string | null): DataNode[] => childrenOf(parentId).filter((node) => !search || node.title.includes(search) || node.code.toLowerCase().includes(search.toLowerCase()) || items.some((c) => c.parentId === node.id && (c.title.includes(search) || c.code.toLowerCase().includes(search.toLowerCase())))).map((node) => ({
      key: node.id, title: <span className="pm-tree-title"><span className={`pm-tree-dot kind-${node.kind}`} /><span>{node.title}</span><small dir="ltr">{node.code}</small></span>, children: build(node.id),
    }));
    return build(null);
  }, [items, search]);

  const openEdit = (record?: TreeItem, parentId?: string | null) => {
    setEdit({ open: true, record, parentId: parentId ?? null });
    form.setFieldsValue(record ?? { title: '', code: '', kind: 'equipment', meta: '', parentId: parentId ?? (selected?.id ?? null) });
  };
  const save = async () => {
    try {
      const values = await form.validateFields();
      const parentId = edit.record ? edit.record.parentId : (values.parentId ?? null);
      const parent = items.find((i) => i.id === parentId);
      if (parentId && parent && !items.some((i) => i.id === parentId)) { message.error('گره والد معتبر نیست'); return; }
      if (edit.record) {
        updateItem(collection, edit.record.id, { ...values, parentId });
        addLog('ویرایش گره ساختار درختی', edit.record.code);
      } else {
        const item: TreeItem = { id: newId('node'), parentId, title: values.title, code: values.code, kind: values.kind as TreeItem['kind'], meta: values.meta || undefined };
        addItem(collection, item); addLog('افزودن گره ساختار درختی', item.code); setSelectedId(item.id); if (parentId) setExpandedKeys((k) => [...new Set([...k, parentId])]);
      }
      message.success('گره ذخیره شد'); setEdit({ open: false });
    } catch { /* validation */ }
  };
  const removeSelected = () => {
    if (!selected) { message.warning('گرهی انتخاب نشده است'); return; }
    const descendants: string[] = []; const collect = (nodeId: string) => { items.filter((i) => i.parentId === nodeId).forEach((c) => { descendants.push(c.id); collect(c.id); }); }; collect(selected.id);
    Modal.confirm({ title: 'حذف گره', content: `آیا از حذف «${selected.title}» و ${descendants.length} زیرمجموعه آن اطمینان دارید؟`, okText: 'حذف', cancelText: 'انصراف', okButtonProps: { danger: true }, onOk: () => { [...descendants, selected.id].forEach((nodeId) => removeItem(collection, nodeId)); setSelectedId(null); addLog('حذف گره ساختار درختی', selected.code); message.success('گره حذف شد'); } });
  };
  const docs = selected ? documents.filter((d) => d.entityId === selected.id || (selected.kind === 'equipment' && d.entityId.startsWith('TW-'))) : [];

  return (
    <div className="pm-module tree-module">
      <div className="tree-layout">
        <Card size="small" className="tree-pane" title={<span><ApartmentOutlined /> {variant === 'network' ? 'ساختار درختی شبکه انتقال' : 'درخت سرشاخه و انواع عیوب'}</span>}
          extra={<Space size={4}><Button size="small" icon={<ReloadOutlined />} onClick={() => { setSearch(''); setExpandedKeys(items.filter((i) => !i.parentId).map((i) => i.id)); }}>تازه‌سازی</Button></Space>}>
          <Input.Search allowClear placeholder="جستجوی عنوان یا کد گره" value={search} onChange={(e) => { setSearch(e.target.value); if (e.target.value) setExpandedKeys(items.map((i) => i.id)); }} style={{ marginBottom: 10 }} />
          {treeData.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="گره‌ای یافت نشد" /> : (
            <Tree blockNode showLine={false} treeData={treeData} expandedKeys={expandedKeys} selectedKeys={selectedId ? [selectedId] : []} onExpand={(keys) => setExpandedKeys(keys as string[])} onSelect={(keys) => { if (keys[0]) setSelectedId(String(keys[0])); }} className="pm-tree" />
          )}
          <div className="tree-legend"><span><i className="kind-network" />شبکه</span><span><i className="kind-area" />امور</span><span><i className="kind-line" />خط</span><span><i className="kind-post" />پست</span><span><i className="kind-equipment" />تجهیز</span><span><i className="kind-defect" />عیب</span></div>
        </Card>
        <Card size="small" className="tree-detail-pane" title={selected ? 'مشخصات گره انتخاب‌شده' : 'جزئیات گره'}>
          {selected ? (
            <div className="tree-detail">
              <div className="tree-detail-hero"><span className={`pm-tree-kind kind-${selected.kind}`}>{({ network: 'شبکه', area: 'امور', line: 'خط انتقال', post: 'پست انتقال', bay: 'بی', equipment: 'تجهیز', defect: 'عیب', section: 'بخش' } as Record<string, string>)[selected.kind] ?? selected.kind}</span><h3>{selected.title}</h3><p dir="ltr" className="mono">{selected.code}</p></div>
              <div className="pm-detail-grid">
                <div><span>والد</span><strong>{items.find((i) => i.id === selected.parentId)?.title ?? 'ریشه'}</strong></div>
                <div><span>تعداد فرزندان</span><strong>{childrenOf(selected.id).length}</strong></div>
                <div><span>نوع گره</span><strong>{({ network: 'شبکه', area: 'امور', line: 'خط انتقال', post: 'پست انتقال', bay: 'بی', equipment: 'تجهیز', defect: 'عیب', section: 'بخش' } as Record<string, string>)[selected.kind] ?? selected.kind}</strong></div>
                <div><span>توضیح / مشخصه</span><strong>{selected.meta || '—'}</strong></div>
              </div>
              <Space wrap>
                <Button type="primary" icon={<PlusOutlined />} onClick={() => openEdit(undefined, selected.id)}>افزودن زیرمجموعه</Button>
                <Button icon={<EditOutlined />} onClick={() => openEdit(selected)}>ویرایش</Button>
                <Button danger icon={<DeleteOutlined />} onClick={removeSelected}>حذف</Button>
              </Space>
              <Space wrap>
                <Button icon={<EyeOutlined />} onClick={() => { sendMapCommand({ type: 'home' }); message.info('محدوده گره روی نقشه نمایش داده شد'); }}>نمایش روی نقشه</Button>
                <Button icon={<FileTextOutlined />} onClick={() => setDocsOpen(true)}>نمایش مستندات ({docs.length})</Button>
              </Space>
              <div className="tree-children-list">
                <h4>فرزندان مستقیم</h4>
                {childrenOf(selected.id).length === 0 ? <p className="pm-muted">این گره فرزندی ندارد.</p> : childrenOf(selected.id).map((child) => (
                  <button key={child.id} type="button" className="tree-child-row" onClick={() => setSelectedId(child.id)}><span className={`pm-tree-dot kind-${child.kind}`} /><span>{child.title}</span><small dir="ltr">{child.code}</small></button>
                ))}
              </div>
            </div>
          ) : <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="یک گره را از درخت انتخاب کنید" />}
        </Card>
      </div>

      <Modal open={edit.open} title={edit.record ? 'ویرایش گره' : 'افزودن گره جدید'} onCancel={() => setEdit({ open: false })} onOk={() => { void save(); }} okText="ذخیره" cancelText="انصراف" destroyOnHidden>
        <Form form={form} layout="vertical" className="pm-form-grid">
          <Form.Item name="title" label="عنوان" rules={[{ required: true, message: 'عنوان را وارد کنید' }]} className="span-2"><Input /></Form.Item>
          <Form.Item name="code" label="کد" rules={[{ required: true, message: 'کد را وارد کنید' }]}><Input dir="ltr" /></Form.Item>
          <Form.Item name="kind" label="نوع گره" rules={[{ required: true }]}><Select options={[
            { value: 'equipment', label: 'تجهیز' }, { value: 'line', label: 'خط انتقال' }, { value: 'post', label: 'پست انتقال' }, { value: 'bay', label: 'بی' }, { value: 'defect', label: 'عیب' }, { value: 'section', label: 'بخش' },
          ]} /></Form.Item>
          <Form.Item name="parentId" label="گره والد"><Select allowClear placeholder="ریشه باشد" options={items.filter((i) => i.id !== edit.record?.id).map((i) => ({ value: i.id, label: `${i.title} (${i.code})` }))} showSearch optionFilterProp="label" /></Form.Item>
          <Form.Item name="meta" label="توضیح / مشخصه"><Input placeholder="مثلاً ۲۳۰ کیلوولت" /></Form.Item>
        </Form>
      </Modal>

      <Drawer open={docsOpen} onClose={() => setDocsOpen(false)} width={460} title={`مستندات «${selected?.title ?? ''}»`} rootClassName="ws-drawer-root">
        {docs.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="مستندی برای این گره ثبت نشده است" /> : docs.map((d) => (
          <div key={d.id} className="pm-doc-row"><FileTextOutlined /><div><strong>{d.title}</strong><small dir="ltr">{d.fileName} · {d.size}</small></div><span>{formatJalali(d.date)}</span></div>
        ))}
      </Drawer>
    </div>
  );
}
