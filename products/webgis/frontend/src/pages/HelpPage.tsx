import { useState } from 'react';
import { Button, Card, Modal, Tag } from 'antd';
import { BookOutlined, DownloadOutlined, EyeOutlined, PlayCircleOutlined, SafetyCertificateOutlined, VideoCameraOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';

const PDFS = [
  { key: 'guide', file: '/help/webgis-user-guide.pdf', title: 'help.pdfTitle', desc: 'help.pdfDesc', icon: <BookOutlined /> },
  { key: 'tavanir', file: '/help/tavanir-instructions.pdf', title: 'help.tavanirTitle', desc: 'help.tavanirDesc', icon: <SafetyCertificateOutlined /> },
];
const VIDEOS = [
  { key: 'getting-started', file: '/help/videos/getting-started.webm', title: 'help.video1', desc: 'help.video1Desc' },
  { key: 'search-identify', file: '/help/videos/search-identify.webm', title: 'help.video2', desc: 'help.video2Desc' },
  { key: 'spatial-entry', file: '/help/videos/spatial-entry.webm', title: 'help.video3', desc: 'help.video3Desc' },
  { key: 'monitoring', file: '/help/videos/monitoring.webm', title: 'help.video4', desc: 'help.video4Desc' },
];

export default function HelpPage() {
  const { t } = useTranslation();
  const [previewPdf, setPreviewPdf] = useState<(typeof PDFS)[number] | null>(null);
  return (
    <div className="page-wrap help-page">
      <header className="page-head">
        <div>
          <span className="eyebrow">WebGIS · {t('nav.help')}</span>
          <h1 className="page-title">{t('help.title')}</h1>
          <p className="page-sub">{t('help.subtitle')}</p>
        </div>
      </header>

      <section className="help-section" aria-label={t('help.pdfTitle')}>
        <div className="help-pdf-grid">
          {PDFS.map((pdf) => (
            <Card key={pdf.key} className="help-pdf-card" styles={{ body: { padding: 22 } }}>
              <div className="help-pdf-cover" aria-hidden="true">
                <span className="help-pdf-icon">{pdf.icon}</span>
                <div className="help-pdf-cover-lines"><i /><i /><i /><i /></div>
                <strong>PDF</strong>
              </div>
              <div className="help-pdf-body">
                <Tag color="cyan">PDF</Tag>
                <h3>{t(pdf.title)}</h3>
                <p>{t(pdf.desc)}</p>
                <div className="help-pdf-actions">
                  <Button type="primary" icon={<EyeOutlined />} onClick={() => setPreviewPdf(pdf)}>{t('help.openPdf')}</Button>
                  <a href={pdf.file} download><Button icon={<DownloadOutlined />}>{t('help.downloadPdf')}</Button></a>
                </div>
              </div>
            </Card>
          ))}
        </div>
      </section>

      <section className="help-section" aria-label={t('help.videosTitle')}>
        <div className="section-heading">
          <div><span className="eyebrow"><VideoCameraOutlined /> {t('help.videosTitle')}</span><h2>{t('help.videosTitle')}</h2><p>{t('help.videosSubtitle')}</p></div>
        </div>
        <div className="help-video-grid">
          {VIDEOS.map((video) => (
            <Card key={video.key} className="help-video-card" styles={{ body: { padding: 12 } }}>
              <video controls preload="metadata" playsInline aria-label={t(video.title)}>
                <source src={video.file} type="video/webm" />
              </video>
              <div className="help-video-meta">
                <div><h3><PlayCircleOutlined /> {t(video.title)}</h3><p>{t(video.desc)}</p></div>
                <Tag>0:05</Tag>
              </div>
            </Card>
          ))}
        </div>
      </section>

      <section className="help-tips" aria-label={t('help.tipsTitle')}>
        <span className="eyebrow">{t('help.tipsTitle')}</span>
        <div className="help-tips-grid">
          <div><b>01</b><p>{t('help.tip1')}</p></div>
          <div><b>02</b><p>{t('help.tip2')}</p></div>
          <div><b>03</b><p>{t('help.tip3')}</p></div>
        </div>
      </section>

      <Modal open={!!previewPdf} onCancel={() => setPreviewPdf(null)} title={previewPdf ? t(previewPdf.title) : ''} width="min(960px, 94vw)" footer={previewPdf ? [
        <a key="download" href={previewPdf.file} download><Button icon={<DownloadOutlined />}>{t('help.downloadPdf')}</Button></a>,
        <Button key="close" type="primary" onClick={() => setPreviewPdf(null)}>{t('common.close')}</Button>,
      ] : null}>
        {previewPdf ? <iframe className="help-pdf-frame" src={previewPdf.file} title={t(previewPdf.title)} /> : null}
      </Modal>
    </div>
  );
}
