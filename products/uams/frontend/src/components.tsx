import { useEffect, useMemo, useState } from 'react';
import { Alert, Drawer, Input, Spin, Tag, Tree } from 'antd';
import type { DataNode } from 'antd/es/tree';
import { useQuery } from '@tanstack/react-query';
import { api, ApiError } from './api';
import { formatJalali, gregorianToJalaliText, jalaliTextToGregorian, todayGregorianDate } from './utils';
import { message } from 'antd';

export function JalaliDate({ value, withTime = true }: { value?: string | null; withTime?: boolean }) {
  if (!value) return <span className="muted">—</span>;
  return (
    <span title={new Date(value).toLocaleString('fa-IR')} className="jalali-date">
      {formatJalali(value, withTime)}
    </span>
  );
}

export function JalaliDateInput(props: {
  value?: string | null;
  onChange?: (value: string | null) => void;
  allowClear?: boolean;
  placeholder?: string;
  style?: React.CSSProperties;
  disabled?: boolean;
}) {
  const { value, onChange, allowClear = true, placeholder = '۱۴۰۵/۰۹/۲۵', style, disabled } = props;
  const [text, setText] = useState('');

  useEffect(() => {
    setText(value ? gregorianToJalaliText(value) : '');
  }, [value]);

  const commit = () => {
    const trimmed = text.trim();
    if (!trimmed) {
      if (allowClear) onChange?.(null);
      else setText(gregorianToJalaliText(value ?? todayGregorianDate()));
      return;
    }
    const gregorian = jalaliTextToGregorian(trimmed);
    if (!gregorian) {
      message.error('تاریخ شمسی واردشده معتبر نیست؛ قالب صحیح: سال/ماه/روز مانند ۱۴۰۵/۰۹/۲۵');
      setText(value ? gregorianToJalaliText(value) : '');
      return;
    }
    setText(gregorianToJalaliText(gregorian));
    onChange?.(gregorian);
  };

  return (
    <Input
      dir="ltr"
      aria-label="تاریخ شمسی"
      value={text}
      disabled={disabled}
      placeholder={placeholder}
      style={{ textAlign: 'right', minWidth: 128, ...style }}
      onChange={(e) => setText(e.target.value)}
      onBlur={commit}
      onPressEnter={commit}
      allowClear={allowClear}
    />
  );
}

export function UserChip({ name }: { name?: string | null }) {
  if (!name) return <span className="muted">—</span>;
  return <Tag color="geekblue">{name}</Tag>;
}

export function ActiveTag({ active }: { active: boolean }) {
  return active ? <Tag color="success">فعال</Tag> : <Tag color="default">غیرفعال</Tag>;
}

export function AccessTreeDrawer(props: {
  open: boolean;
  onClose: () => void;
  subjectType: 'user' | 'group' | 'role';
  subjectId?: string | null;
  title: string;
}) {
  const { open, onClose, subjectType, subjectId, title } = props;
  const query = useQuery({
    queryKey: ['access-tree', subjectType, subjectId],
    queryFn: () => api<{ items: any[] }>(`/api/v1/access/tree?subjectType=${subjectType}&subjectId=${subjectId}`),
    enabled: open && !!subjectId,
  });

  const treeData = useMemo<DataNode[]>(() => {
    const items: any[] = query.data?.items ?? [];
    const byParent = new Map<string, any[]>();
    const ids = new Set(items.map((i) => i.id));
    for (const item of items) {
      const key = item.parentId && ids.has(item.parentId) ? item.parentId : '__root__';
      if (!byParent.has(key)) byParent.set(key, []);
      byParent.get(key)!.push(item);
    }
    const build = (parent: string): DataNode[] => (byParent.get(parent) ?? [])
      .sort((a, b) => (a.sortOrder - b.sortOrder) || String(a.title).localeCompare(String(b.title), 'fa'))
      .map((item) => ({
        key: item.id,
        selectable: false,
        title: (
          <span
            className={`access-node tree-${item.color} ${!item.isActivityEnabled ? 'tree-disabled' : ''}`}
            title={item.color === 'gray' ? 'خارج از حوزه مدیریت شما' : item.isDenied ? 'منع دسترسی' : item.hasPermission ? 'دارای دسترسی' : 'بدون دسترسی'}
          >
            <span className={`access-dot dot-${item.color}`} />
            {item.title}
            {!item.isEnabled ? <Tag className="tiny-tag">غیرفعال</Tag> : null}
          </span>
        ),
        children: build(item.id),
      }));
    return build('__root__');
  }, [query.data]);

  const error = query.error instanceof ApiError ? query.error.message : query.error ? 'خطا در دریافت درخت دسترسی' : null;

  return (
    <Drawer title={title} open={open} onClose={onClose} width={560} destroyOnHidden>
      <div className="legend-row">
        <span><i className="access-dot dot-green" /> دارای دسترسی</span>
        <span><i className="access-dot dot-red" /> منع دسترسی</span>
        <span><i className="access-dot dot-gray" /> خارج از حوزه مدیریت</span>
        <span><del>غیرفعال یا زیر شاخه غیرفعال</del></span>
      </div>
      {query.isLoading ? <div className="center-pad"><Spin /></div> : null}
      {error ? <Alert type="error" showIcon message={error} /> : null}
      {query.data && treeData.length === 0 ? <Alert type="info" message="فعالیتی برای نمایش وجود ندارد" /> : null}
      {query.data && treeData.length > 0 ? (
        <Tree
          key={treeData.length + ':' + subjectId}
          treeData={treeData}
          defaultExpandAll
          showLine={{ showLeafIcon: false }}
          blockNode
          className="access-tree"
        />
      ) : null}
    </Drawer>
  );
}
