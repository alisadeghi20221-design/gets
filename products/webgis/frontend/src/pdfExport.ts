/** Dependency-free helpers for exporting the current map view as a single-page PDF. */

export interface MapPdfImage {
  /** Complete JPEG file bytes (Canvas `toDataURL('image/jpeg')` output). */
  jpeg: Uint8Array;
  width: number;
  height: number;
}

const A4_LONG_EDGE = 841.89;
const A4_SHORT_EDGE = 595.28;

/** Decodes a base64 JPEG data URL produced by a canvas into raw bytes. */
export function jpegBytesFromDataUrl(dataUrl: string): Uint8Array {
  const match = /^data:image\/jpeg;base64,([A-Za-z0-9+/=\s]+)$/.exec(dataUrl ?? '');
  if (!match) throw new Error('فرمت تصویر خروجی برای PDF معتبر نیست');
  const binary = atob(match[1].replace(/\s+/g, ''));
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  if (bytes.length < 4 || bytes[0] !== 0xff || bytes[1] !== 0xd8) throw new Error('تصویر JPEG خروجی معتبر نیست');
  return bytes;
}

/**
 * Builds a minimal valid PDF 1.4 with one page and one DCTDecode (JPEG) image.
 * The page takes the image aspect ratio and is sized like A4 on its long edge.
 */
export function buildMapPdf(image: MapPdfImage): Uint8Array {
  const { jpeg, width, height } = image ?? ({} as MapPdfImage);
  if (!(jpeg instanceof Uint8Array) || jpeg.length === 0) throw new Error('تصویر نقشه برای خروجی PDF خالی است');
  if (!Number.isFinite(width) || !Number.isFinite(height) || width <= 0 || height <= 0) {
    throw new Error('ابعاد تصویر نقشه برای خروجی PDF نامعتبر است');
  }
  const pixelWidth = Math.round(width);
  const pixelHeight = Math.round(height);
  const pageWidth = pixelWidth >= pixelHeight ? A4_LONG_EDGE : A4_SHORT_EDGE;
  const pageHeight = Number(((pageWidth * pixelHeight) / pixelWidth).toFixed(2));
  const pageWidthText = pageWidth === A4_LONG_EDGE ? '841.89' : '595.28';
  const content = `q\n${pageWidthText} 0 0 ${pageHeight} 0 0 cm\n/Im0 Do\nQ\n`;

  const encoder = new TextEncoder();
  const parts: Uint8Array[] = [];
  let length = 0;
  const push = (chunk: string | Uint8Array) => {
    const bytes = typeof chunk === 'string' ? encoder.encode(chunk) : chunk;
    parts.push(bytes);
    length += bytes.length;
  };

  push('%PDF-1.4\n');
  push(new Uint8Array([0x25, 0xe2, 0xe3, 0xcf, 0xd3, 0x0a]));

  const offsets: number[] = [];
  offsets[1] = length;
  push('1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n');
  offsets[2] = length;
  push('2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n');
  offsets[3] = length;
  push(`3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${pageWidthText} ${pageHeight}] /Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>\nendobj\n`);
  offsets[4] = length;
  push(`4 0 obj\n<< /Type /XObject /Subtype /Image /Width ${pixelWidth} /Height ${pixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${jpeg.length} >>\nstream\n`);
  push(jpeg);
  push('\nendstream\nendobj\n');
  offsets[5] = length;
  push(`5 0 obj\n<< /Length ${content.length} >>\nstream\n${content}endstream\nendobj\n`);

  const xrefOffset = length;
  let xref = 'xref\n0 6\n0000000000 65535 f \n';
  for (let i = 1; i <= 5; i++) xref += `${String(offsets[i]).padStart(10, '0')} 00000 n \n`;
  xref += `trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n${xrefOffset}\n%%EOF\n`;
  push(xref);

  const output = new Uint8Array(length);
  let cursor = 0;
  for (const part of parts) {
    output.set(part, cursor);
    cursor += part.length;
  }
  return output;
}

/** ASCII filename for the downloaded map PDF, e.g. `map-view-20261229-104500.pdf`. */
export function pdfFilename(date: Date = new Date()): string {
  const pad = (value: number) => String(value).padStart(2, '0');
  return `map-view-${date.getFullYear()}${pad(date.getMonth() + 1)}${pad(date.getDate())}-${pad(date.getHours())}${pad(date.getMinutes())}${pad(date.getSeconds())}.pdf`;
}
