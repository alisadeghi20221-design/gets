import { useState } from 'react';
import { Button, Card, Input, Modal, Table, Tag, message } from 'antd';
import { ReloadOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, buildQuery } from '../api';
import { JalaliDate } from '../components';
import type { PageResult } from '../types';
import { showApiError } from '../utils';

export default function SessionsPage() {
  const queryClient = useQueryClient();
  const [page, setPage] = useState(1); const [pageSize, setPageSize] = useState(20);
  const [searchInput, setSearchInput] = useState(''); const [search, setSearch] = useState('');
  const [sortBy, setSortBy] = useState('lastActivity'); const [sortDir, setSortDir] = useState('desc');
  const [selected, setSelected] = useState<React.Key[]>([]);
  const [terminating, setTerminating] = useState(false);
  const params = { search, page, pageSize, sortBy, sortDir };
  const query = useQuery({ queryKey: ['active-sessions', params], queryFn: () => api<PageResult>(`/api/v1/sessions/active${buildQuery(params)}`), refetchInterval: 30_000 });

  const terminate = () => {
    if (selected.length === 0) { message.warning('حداقل یک نشست را انتخاب کنید'); return; }
    Modal.confirm({
      title: 'خاتمه نشست‌های انتخاب‌شده',
      content: `آیا از خاتمه ${selected.length} نشست انتخاب‌شده مطمئن هستید؟ علت خروج این نشست‌ها «خاتمه نشست» ثبت می‌شود و کاربران مربوط بلافاصله از زیرسامانه خارج می‌شوند. این عملیات حساب را غیرفعال یا مجوزها را لغو نمی‌کند.`,
      okText: 'خاتمه نشست', cancelText: 'انصراف', okButtonProps: { danger: true },
      onOk: async () => {
        setTerminating(true);
        try {
          const result = await api<any>('/api/v1/sessions/terminate', { method: 'POST', body: { sessionIds: selected } });
          message.success(result.message || 'خاتمه نشست انجام شد');
          setSelected([]);
          await queryClient.invalidateQueries({ queryKey: ['active-sessions'] });
        } catch (error) { showApiError(error); } finally { setTerminating(false); }
      },
    });
  };

  return (
    <div>
      <div className="page-head">
        <div><h1 className="page-title">نشست‌های فعال</h1><p className="page-sub">فهرست همه نشست‌های فعال سازمان (نه فقط نشست‌های پنل مدیریت). وضعیت برخط بر اساس نشانه‌های حضور سه دقیقه اخیر محاسبه می‌شود و مبنای خروج بیکاری نیست.</p></div>
        <div className="page-actions"><Button icon={<ReloadOutlined />} onClick={() => { void query.refetch(); }}>تازه‌سازی</Button><Button danger disabled={selected.length === 0} loading={terminating} onClick={terminate}>خاتمه نشست ({selected.length})</Button></div>
      </div>
      <Card className="page-card">
        <div className="toolbar">
          <Input.Search className="search-wide" allowClear placeholder="جست‌وجوی نام کاربری، نام نمایشی یا زیرسامانه" value={searchInput} onChange={(e) => setSearchInput(e.target.value)} onSearch={(v) => { setPage(1); setSearch(v.trim()); }} />
          {search ? <Button type="link" onClick={() => { setSearch(''); setSearchInput(''); setPage(1); }}>حذف فیلتر</Button> : null}
          <span className="soft-text">به‌روزرسانی خودکار هر ۳۰ ثانیه</span>
        </div>
        <Table rowKey="id" loading={query.isLoading} dataSource={query.data?.items ?? []} scroll={{ x: 1080 }} locale={{ emptyText: 'در حال حاضر نشست فعالی وجود ندارد' }}
          rowSelection={{ selectedRowKeys: selected, onChange: (keys) => setSelected(keys) }}
          pagination={{ current: page, pageSize, total: query.data?.total ?? 0, showSizeChanger: true, pageSizeOptions: [20, 50, 100], showTotal: (t) => `${t} نشست فعال` }}
          onChange={(p, _f, sorter: any) => {
            setPage(p.current ?? 1); setPageSize(p.pageSize ?? 20);
            if (sorter?.field) {
              const map: Record<string, string> = { username: 'username', subsystemTitle: 'subsystem', loginAtUtc: 'login', lastActivityAtUtc: 'lastActivity' };
              setSortBy(map[String(sorter.field)] ?? 'lastActivity'); setSortDir(sorter.order === 'descend' ? 'desc' : 'asc');
            }
          }}
          columns={[
            { title: 'نام کاربری', dataIndex: 'username', sorter: true, render: (v: string) => <span dir="ltr" style={{ fontWeight: 650 }}>{v}</span> },
            { title: 'نام نمایشی', dataIndex: 'displayName' },
            { title: 'زیرسامانه', dataIndex: 'subsystemTitle', sorter: true },
            { title: 'زمان ورود', dataIndex: 'loginAtUtc', sorter: true, render: (v: string) => <JalaliDate value={v} /> },
            { title: 'آخرین فعالیت', dataIndex: 'lastActivityAtUtc', sorter: true, render: (v: string) => <JalaliDate value={v} /> },
            { title: 'حضور', key: 'online', render: (_: any, r: any) => r.online ? <span className="session-online"><i className="pulse" /> برخط</span> : <span className="session-online offline"><i className="pulse" /> حضور اخیر ثبت نشده</span> },
            { title: 'نشانی شبکه', dataIndex: 'ipAddress', render: (v: string) => <span dir="ltr">{v}</span> },
            { title: 'سیستم‌عامل', key: 'os', render: (_: any, r: any) => <span>{r.osType} {r.osVersion}</span> },
          ]} />
      </Card>
    </div>
  );
}
