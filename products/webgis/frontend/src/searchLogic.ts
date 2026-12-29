/**
 * Dependency-free attribute search used by the advanced search panel of the map.
 * Simple mode matches one layer/field/value; advanced mode evaluates a small,
 * SQL-like WHERE expression locally (no eval, no server round-trip).
 */
import type { EntitySchema, FieldType, GeoFeature } from './types';

export type SearchOperator =
  | 'contains' | 'equals' | 'notEquals' | 'startsWith' | 'endsWith'
  | 'gt' | 'gte' | 'lt' | 'lte';

export interface SearchFieldMeta {
  key: string;
  title: string;
  type: FieldType;
  enumValues?: { code: string; title: string }[] | null;
  unit?: string | null;
}

/** Minimal catalogue shapes needed to resolve labels and enum titles for a feature. */
export interface SearchLayer {
  id: string;
  title: string;
  typeId: string;
}

export interface SearchEntityType {
  id: string;
  title: string;
  schema: EntitySchema | null;
}

export interface SearchContext {
  layerById: ReadonlyMap<string, SearchLayer>;
  typeById: ReadonlyMap<string, SearchEntityType>;
}

export interface SimpleSearchParams {
  layerId: string;
  fieldKey: string;
  operator: SearchOperator;
  value: string;
}

export class SearchQueryError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'SearchQueryError';
  }
}

export const SEARCH_OPERATOR_LABELS: Record<SearchOperator, string> = {
  contains: 'شامل',
  equals: 'برابر با',
  notEquals: 'نابرابر با',
  startsWith: 'شروع با',
  endsWith: 'پایان با',
  gt: 'بزرگ‌تر از',
  gte: 'بزرگ‌تر یا مساوی',
  lt: 'کوچک‌تر از',
  lte: 'کوچک‌تر یا مساوی',
};

export const COMMON_SEARCH_FIELDS: SearchFieldMeta[] = [
  { key: 'businessCode', title: 'کد شناسایی', type: 'string' },
  { key: 'areaTitle', title: 'امور', type: 'string' },
  { key: 'typeTitle', title: 'نوع عارضه', type: 'string' },
  { key: 'layerTitle', title: 'لایه', type: 'string' },
  { key: 'state', title: 'وضعیت', type: 'string' },
];

const COMMON_FIELD_KEYS = new Set(COMMON_SEARCH_FIELDS.map((field) => field.key));

export function operatorsForField(type: FieldType): SearchOperator[] {
  if (type === 'string') return ['contains', 'equals', 'notEquals', 'startsWith', 'endsWith'];
  if (type === 'boolean' || type === 'enum') return ['equals', 'notEquals'];
  return ['equals', 'notEquals', 'gt', 'gte', 'lt', 'lte'];
}

/** Fields available in simple mode for a layer: common feature properties plus the layer type's schema. */
export function getSearchFields(layer: SearchLayer, type: SearchEntityType | undefined | null): SearchFieldMeta[] {
  const fields: SearchFieldMeta[] = [...COMMON_SEARCH_FIELDS];
  const seen = new Set(fields.map((field) => field.key));
  for (const field of type?.schema?.fields ?? []) {
    if (seen.has(field.key)) continue;
    seen.add(field.key);
    fields.push({ key: field.key, title: field.title, type: field.type, enumValues: field.enumValues, unit: field.unit });
  }
  return fields;
}

/** Union of every field key that can appear in an advanced query. */
export function getKnownFieldKeys(ctx: SearchContext): string[] {
  const keys = new Set<string>(COMMON_FIELD_KEYS);
  for (const type of ctx.typeById.values()) {
    for (const field of type.schema?.fields ?? []) keys.add(field.key);
  }
  return [...keys];
}

/** Reads the raw value of a field for one feature, resolving common labels through the catalogue. */
export function fieldValue(feature: GeoFeature, key: string, ctx: SearchContext): unknown {
  const p = feature.properties;
  switch (key) {
    case 'businessCode': return p.businessCode;
    case 'areaTitle': return p.areaTitle ?? '';
    case 'areaCode': return p.areaCode ?? '';
    case 'state': return p.state;
    case 'typeTitle': return ctx.typeById.get(p.typeId)?.title ?? p.typeCode;
    case 'typeCode': return p.typeCode;
    case 'layerTitle': return ctx.layerById.get(p.layerId)?.title ?? p.layerCode;
    case 'layerCode': return p.layerCode;
    default: return (p.attrs ?? {})[key];
  }
}

function fieldMetaFor(feature: GeoFeature, key: string, ctx: SearchContext): SearchFieldMeta | undefined {
  const common = COMMON_SEARCH_FIELDS.find((field) => field.key === key);
  if (common) return common;
  const ownType = ctx.typeById.get(feature.properties.typeId);
  const own = ownType?.schema?.fields?.find((field) => field.key === key);
  if (own) return own;
  for (const type of ctx.typeById.values()) {
    const field = type.schema?.fields?.find((item) => item.key === key);
    if (field) return field;
  }
  return undefined;
}

function normalizeText(value: unknown): string {
  return String(value ?? '').trim().toLowerCase();
}

function parseBoolean(value: unknown): boolean | null {
  if (typeof value === 'boolean') return value;
  const text = normalizeText(value);
  if (['true', '1', 'yes', 'بله', 'فعال'].includes(text)) return true;
  if (['false', '0', 'no', 'خیر', 'غیرفعال'].includes(text)) return false;
  return null;
}

/** Textual candidates for a raw value; enum codes also match their Persian titles. */
function textCandidates(actual: unknown, meta?: SearchFieldMeta): string[] {
  if (actual === null || actual === undefined) return [];
  if (typeof actual === 'boolean') return actual ? ['true', 'بله', 'yes', '1'] : ['false', 'خیر', 'no', '0'];
  const raw = String(actual);
  const values = new Set<string>([normalizeText(raw)]);
  if (meta?.type === 'enum' && meta.enumValues) {
    for (const item of meta.enumValues) {
      if (item.code === raw || normalizeText(item.title) === normalizeText(raw)) {
        values.add(normalizeText(item.code));
        values.add(normalizeText(item.title));
      }
    }
  }
  return [...values];
}

function looseEquals(actual: unknown, expected: unknown, meta?: SearchFieldMeta): boolean {
  if (actual === null || actual === undefined) return false;
  if (expected === null || expected === undefined) return false;
  if (typeof actual === 'boolean' || typeof expected === 'boolean') {
    const a = parseBoolean(actual);
    const b = parseBoolean(expected);
    if (a !== null && b !== null) return a === b;
  }
  if (typeof actual === 'number' || typeof expected === 'number') {
    const a = Number(actual);
    const b = Number(expected);
    if (Number.isFinite(a) && Number.isFinite(b) && String(actual).trim() !== '' && String(expected).trim() !== '') return a === b;
  }
  const target = normalizeText(expected);
  return textCandidates(actual, meta).some((candidate) => candidate === target);
}

/** SQL-ish null ordering: numbers numerically, everything else lexicographically (ISO dates work too). */
function compareOrdered(actual: unknown, expected: unknown): number | null {
  if (actual === null || actual === undefined || expected === null || expected === undefined) return null;
  const aText = String(actual).trim();
  const bText = String(expected).trim();
  if (aText === '' || bText === '') return null;
  if (typeof actual !== 'string' || typeof expected !== 'string') {
    const a = Number(aText);
    const b = Number(bText);
    if (Number.isFinite(a) && Number.isFinite(b)) return a === b ? 0 : (a < b ? -1 : 1);
  }
  const a = aText.toLowerCase();
  const b = bText.toLowerCase();
  return a === b ? 0 : (a < b ? -1 : 1);
}

function likeRegExp(pattern: string): RegExp {
  let source = '^';
  for (const ch of pattern.trim()) {
    if (ch === '%') source += '.*';
    else if (ch === '_') source += '.';
    else source += ch.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  }
  source += '$';
  return new RegExp(source, 'i');
}

function matchesOperator(actual: unknown, operator: SearchOperator, expected: string, meta?: SearchFieldMeta): boolean {
  if (actual === null || actual === undefined) return false;
  const target = normalizeText(expected);
  switch (operator) {
    case 'contains':
      return textCandidates(actual, meta).some((candidate) => candidate.includes(target));
    case 'equals':
      return looseEquals(actual, expected, meta);
    case 'notEquals':
      return !looseEquals(actual, expected, meta);
    case 'startsWith':
      return textCandidates(actual, meta).some((candidate) => candidate.startsWith(target));
    case 'endsWith':
      return textCandidates(actual, meta).some((candidate) => candidate.endsWith(target));
    case 'gt':
    case 'gte':
    case 'lt':
    case 'lte': {
      const diff = compareOrdered(actual, expected);
      if (diff === null) return false;
      if (operator === 'gt') return diff > 0;
      if (operator === 'gte') return diff >= 0;
      if (operator === 'lt') return diff < 0;
      return diff <= 0;
    }
    default:
      return false;
  }
}

export function runSimpleSearch(features: GeoFeature[], params: SimpleSearchParams, ctx: SearchContext): GeoFeature[] {
  const { layerId, fieldKey, operator, value } = params;
  if (!value.trim()) throw new SearchQueryError('مقدار جست‌وجو را وارد کنید');
  const layer = ctx.layerById.get(layerId);
  if (!layer) throw new SearchQueryError('لایه انتخاب‌شده یافت نشد');
  const fields = getSearchFields(layer, ctx.typeById.get(layer.typeId));
  const field = fields.find((item) => item.key === fieldKey);
  if (!field) throw new SearchQueryError(`فیلد «${fieldKey}» در این لایه وجود ندارد`);
  if (!operatorsForField(field.type).includes(operator)) throw new SearchQueryError('این عملگر برای نوع فیلد انتخاب‌شده پشتیبانی نمی‌شود');
  if ((operator === 'gt' || operator === 'gte' || operator === 'lt' || operator === 'lte')
    && (field.type === 'integer' || field.type === 'decimal') && !Number.isFinite(Number(value.trim()))) {
    throw new SearchQueryError('برای این عملگر مقدار باید عددی باشد');
  }
  return features.filter((feature) => feature.properties.layerId === layerId
    && matchesOperator(fieldValue(feature, fieldKey, ctx), operator, value, field));
}

// ---------------------------------------------------------------------------
// Advanced query: tokenizer + recursive-descent parser for a safe WHERE subset
// ---------------------------------------------------------------------------

type Literal = string | number | boolean | null;

type CompareOp = 'equals' | 'notEquals' | 'gt' | 'gte' | 'lt' | 'lte' | 'like' | 'notLike';

type QueryNode =
  | { kind: 'and' | 'or'; left: QueryNode; right: QueryNode }
  | { kind: 'not'; expr: QueryNode }
  | { kind: 'compare'; field: string; op: CompareOp; value: Literal }
  | { kind: 'in'; field: string; negate: boolean; values: Literal[] }
  | { kind: 'between'; field: string; negate: boolean; lower: Literal; upper: Literal }
  | { kind: 'null'; field: string; negate: boolean };

type TokenKind = 'ident' | 'string' | 'number' | 'op' | 'lparen' | 'rparen' | 'comma';

interface Token {
  kind: TokenKind;
  value: string;
  pos: number;
}

const KEYWORDS = new Set(['AND', 'OR', 'NOT', 'LIKE', 'ILIKE', 'IN', 'BETWEEN', 'IS', 'NULL', 'TRUE', 'FALSE']);

function tokenize(input: string): Token[] {
  const tokens: Token[] = [];
  let i = 0;
  while (i < input.length) {
    const ch = input[i];
    if (/\s/.test(ch)) { i++; continue; }
    if (ch === '(') { tokens.push({ kind: 'lparen', value: ch, pos: i }); i++; continue; }
    if (ch === ')') { tokens.push({ kind: 'rparen', value: ch, pos: i }); i++; continue; }
    if (ch === ',') { tokens.push({ kind: 'comma', value: ch, pos: i }); i++; continue; }
    if (ch === '\'' || ch === '"') {
      const quote = ch;
      let j = i + 1;
      let value = '';
      let closed = false;
      while (j < input.length) {
        const current = input[j];
        if (current === '\\' && j + 1 < input.length) { value += input[j + 1]; j += 2; continue; }
        if (current === quote) {
          if (input[j + 1] === quote) { value += quote; j += 2; continue; }
          closed = true;
          break;
        }
        value += current;
        j++;
      }
      if (!closed) throw new SearchQueryError(`نقل‌قول در موقعیت ${i + 1} بسته نشده است`);
      tokens.push({ kind: 'string', value, pos: i });
      i = j + 1;
      continue;
    }
    const two = input.slice(i, i + 2);
    if (two === '>=' || two === '<=' || two === '!=' || two === '<>') {
      tokens.push({ kind: 'op', value: two === '<>' ? '!=' : two, pos: i });
      i += 2;
      continue;
    }
    if (ch === '=' || ch === '>' || ch === '<') {
      tokens.push({ kind: 'op', value: ch, pos: i });
      i++;
      continue;
    }
    let j = i;
    while (j < input.length && !/[\s(),=<>!]/.test(input[j])) j++;
    if (j === i) throw new SearchQueryError(`نویسه «${ch}» در موقعیت ${i + 1} در کوئری مجاز نیست`);
    const raw = input.slice(i, j);
    if (/^-?\d+(?:\.\d+)?$/.test(raw)) tokens.push({ kind: 'number', value: raw, pos: i });
    else tokens.push({ kind: 'ident', value: raw, pos: i });
    i = j;
  }
  return tokens;
}

class QueryParser {
  private pos = 0;

  constructor(private readonly tokens: Token[], private readonly knownFields: ReadonlySet<string>) {}

  parse(): QueryNode {
    if (this.tokens.length === 0) throw new SearchQueryError('عبارت کوئری را وارد کنید');
    const node = this.parseOr();
    if (this.pos < this.tokens.length) {
      const token = this.tokens[this.pos];
      throw new SearchQueryError(`عبارت اضافه در کوئری: «${token.value}» (موقعیت ${token.pos + 1})`);
    }
    return node;
  }

  private peek(offset = 0): Token | undefined {
    return this.tokens[this.pos + offset];
  }

  private matchKeyword(keyword: string): boolean {
    const token = this.peek();
    if (token?.kind === 'ident' && token.value.toUpperCase() === keyword) {
      this.pos++;
      return true;
    }
    return false;
  }

  private expectKeyword(keyword: string): void {
    if (!this.matchKeyword(keyword)) {
      const token = this.peek();
      throw new SearchQueryError(`کلمه «${keyword}» انتظار می‌رفت${token ? ` (موقعیت ${token.pos + 1})` : ''}`);
    }
  }

  private parseOr(): QueryNode {
    let left = this.parseAnd();
    while (this.matchKeyword('OR')) left = { kind: 'or', left, right: this.parseAnd() };
    return left;
  }

  private parseAnd(): QueryNode {
    let left = this.parseNot();
    while (this.matchKeyword('AND')) left = { kind: 'and', left, right: this.parseNot() };
    return left;
  }

  private parseNot(): QueryNode {
    if (this.matchKeyword('NOT')) return { kind: 'not', expr: this.parseNot() };
    return this.parsePrimary();
  }

  private parsePrimary(): QueryNode {
    if (this.peek()?.kind === 'lparen') {
      this.pos++;
      const expr = this.parseOr();
      if (this.peek()?.kind !== 'rparen') throw new SearchQueryError('پرانتز در کوئری بسته نشده است');
      this.pos++;
      return expr;
    }
    return this.parseCondition();
  }

  private readValue(what: string): Literal {
    const token = this.peek();
    if (!token) throw new SearchQueryError(`${what} در انتهای کوئری وارد نشده است`);
    if (token.kind === 'string') { this.pos++; return token.value; }
    if (token.kind === 'number') { this.pos++; return Number(token.value); }
    if (token.kind === 'ident') {
      const upper = token.value.toUpperCase();
      if (upper === 'TRUE') { this.pos++; return true; }
      if (upper === 'FALSE') { this.pos++; return false; }
      if (upper === 'NULL') { this.pos++; return null; }
      if (KEYWORDS.has(upper)) throw new SearchQueryError(`${what} معتبر نیست؛ اگر «${token.value}» مقدار است آن را در نقل‌قول بگذارید`);
      this.pos++;
      return token.value;
    }
    throw new SearchQueryError(`${what} نامعتبر است: «${token.value}»`);
  }

  private readValueList(): Literal[] {
    if (this.peek()?.kind !== 'lparen') throw new SearchQueryError('بعد از IN باید فهرست مقادیر داخل پرانتز بیاید');
    this.pos++;
    if (this.peek()?.kind === 'rparen') throw new SearchQueryError('فهرست مقادیر IN خالی است');
    const values: Literal[] = [this.readValue('مقدار IN')];
    while (this.peek()?.kind === 'comma') {
      this.pos++;
      values.push(this.readValue('مقدار IN'));
    }
    if (this.peek()?.kind !== 'rparen') throw new SearchQueryError('فهرست IN باید با پرانتز بسته تمام شود');
    this.pos++;
    return values;
  }

  private readRange(field: string): { lower: Literal; upper: Literal } {
    const lower = this.readValue(`محدوده پایین فیلد «${field}»`);
    this.expectKeyword('AND');
    const upper = this.readValue(`محدوده بالای فیلد «${field}»`);
    return { lower, upper };
  }

  private parseCondition(): QueryNode {
    const fieldToken = this.peek();
    if (!fieldToken || fieldToken.kind !== 'ident' || KEYWORDS.has(fieldToken.value.toUpperCase())) {
      throw new SearchQueryError(fieldToken ? `شرط باید با نام فیلد شروع شود (موقعیت ${fieldToken.pos + 1})` : 'عبارت کوئری ناقص است');
    }
    this.pos++;
    const field = fieldToken.value;
    if (this.knownFields.size > 0 && !this.knownFields.has(field)) {
      throw new SearchQueryError(`فیلد «${field}» شناخته‌شده نیست`);
    }
    const token = this.peek();
    if (!token) throw new SearchQueryError(`عملگر بعد از فیلد «${field}» وارد نشده است`);
    if (token.kind === 'op') {
      this.pos++;
      const table: Record<string, CompareOp> = { '=': 'equals', '!=': 'notEquals', '>': 'gt', '>=': 'gte', '<': 'lt', '<=': 'lte' };
      const op = table[token.value];
      if (!op) throw new SearchQueryError(`عملگر «${token.value}» پشتیبانی نمی‌شود`);
      return { kind: 'compare', field, op, value: this.readValue(`مقدار فیلد «${field}»`) };
    }
    if (token.kind === 'ident') {
      const keyword = token.value.toUpperCase();
      if (keyword === 'LIKE' || keyword === 'ILIKE') {
        this.pos++;
        return { kind: 'compare', field, op: 'like', value: this.readValue(`الگوی LIKE فیلد «${field}»`) };
      }
      if (keyword === 'NOT') {
        this.pos++;
        if (this.matchKeyword('LIKE') || this.matchKeyword('ILIKE')) {
          return { kind: 'compare', field, op: 'notLike', value: this.readValue(`الگوی LIKE فیلد «${field}»`) };
        }
        if (this.matchKeyword('IN')) return { kind: 'in', field, negate: true, values: this.readValueList() };
        if (this.matchKeyword('BETWEEN')) return { kind: 'between', field, negate: true, ...this.readRange(field) };
        throw new SearchQueryError(`عملگر بعد از NOT برای فیلد «${field}» پشتیبانی نمی‌شود`);
      }
      if (keyword === 'IN') { this.pos++; return { kind: 'in', field, negate: false, values: this.readValueList() }; }
      if (keyword === 'BETWEEN') { this.pos++; return { kind: 'between', field, negate: false, ...this.readRange(field) }; }
      if (keyword === 'IS') {
        this.pos++;
        const negate = this.matchKeyword('NOT');
        if (!this.matchKeyword('NULL')) throw new SearchQueryError(`بعد از IS برای فیلد «${field}» باید NULL یا NOT NULL بیاید`);
        return { kind: 'null', field, negate };
      }
      throw new SearchQueryError(`عملگر معتبر بعد از فیلد «${field}» پیدا نشد (موقعیت ${token.pos + 1})`);
    }
    throw new SearchQueryError(`عملگر معتبر بعد از فیلد «${field}» پیدا نشد`);
  }
}

const isBlank = (value: unknown): boolean => value === null || value === undefined || value === '';

function evaluateNode(node: QueryNode, feature: GeoFeature, ctx: SearchContext): boolean {
  switch (node.kind) {
    case 'and': return evaluateNode(node.left, feature, ctx) && evaluateNode(node.right, feature, ctx);
    case 'or': return evaluateNode(node.left, feature, ctx) || evaluateNode(node.right, feature, ctx);
    case 'not': return !evaluateNode(node.expr, feature, ctx);
    case 'null': {
      const blank = isBlank(fieldValue(feature, node.field, ctx));
      return node.negate ? !blank : blank;
    }
    case 'in': {
      const actual = fieldValue(feature, node.field, ctx);
      const meta = fieldMetaFor(feature, node.field, ctx);
      if (isBlank(actual)) return false;
      const found = node.values.some((value) => value !== null && looseEquals(actual, value, meta));
      return node.negate ? !found : found;
    }
    case 'between': {
      const actual = fieldValue(feature, node.field, ctx);
      if (isBlank(actual) || node.lower === null || node.upper === null) return false;
      const low = compareOrdered(actual, node.lower);
      const high = compareOrdered(actual, node.upper);
      if (low === null || high === null) return false;
      const inside = low >= 0 && high <= 0;
      return node.negate ? !inside : inside;
    }
    case 'compare': {
      const actual = fieldValue(feature, node.field, ctx);
      const meta = fieldMetaFor(feature, node.field, ctx);
      if (node.op === 'like' || node.op === 'notLike') {
        if (isBlank(actual) || node.value === null) return false;
        const regex = likeRegExp(String(node.value));
        const matched = textCandidates(actual, meta).some((candidate) => regex.test(candidate));
        return node.op === 'like' ? matched : !matched;
      }
      if (node.value === null) {
        return node.op === 'equals' ? isBlank(actual) : !isBlank(actual);
      }
      if (isBlank(actual)) return false;
      const expected = typeof node.value === 'boolean' ? String(node.value) : node.value;
      switch (node.op) {
        case 'equals': return looseEquals(actual, expected, meta);
        case 'notEquals': return !looseEquals(actual, expected, meta);
        case 'gt': { const diff = compareOrdered(actual, expected); return diff !== null && diff > 0; }
        case 'gte': { const diff = compareOrdered(actual, expected); return diff !== null && diff >= 0; }
        case 'lt': { const diff = compareOrdered(actual, expected); return diff !== null && diff < 0; }
        case 'lte': { const diff = compareOrdered(actual, expected); return diff !== null && diff <= 0; }
        default: return false;
      }
    }
    default:
      return false;
  }
}

/** Parses an advanced search expression; throws SearchQueryError with a Persian message on invalid input. */
export function compileAdvancedQuery(query: string, knownFields?: Iterable<string>): QueryNode {
  const tokens = tokenize(query ?? '');
  return new QueryParser(tokens, new Set(knownFields ?? [])).parse();
}

export function runAdvancedSearch(features: GeoFeature[], query: string, layerId: string | null | undefined, ctx: SearchContext): GeoFeature[] {
  const known = new Set(getKnownFieldKeys(ctx));
  for (const feature of features) for (const key of Object.keys(feature.properties.attrs ?? {})) known.add(key);
  const node = compileAdvancedQuery(query, known);
  const scoped = layerId ? features.filter((feature) => feature.properties.layerId === layerId) : features;
  return scoped.filter((feature) => evaluateNode(node, feature, ctx));
}

// ---------------------------------------------------------------------------
// Advanced attribute table: per-column filters (every field) and row grouping.
// Runs client-side over the already-loaded attribute rows.
// ---------------------------------------------------------------------------

export type TableFilterOperator = SearchOperator | 'isEmpty' | 'isNotEmpty';

export const TABLE_FILTER_OPERATOR_LABELS: Record<TableFilterOperator, string> = {
  ...SEARCH_OPERATOR_LABELS,
  isEmpty: 'خالی است',
  isNotEmpty: 'خالی نیست',
};

export interface TableColumnMeta extends SearchFieldMeta {
  /** Row/attr key to read; defaults to `key` (schema and extra columns use prefixed unique keys). */
  valueKey?: string;
}

export interface ColumnFilter {
  key: string;
  operator: TableFilterOperator;
  value?: string;
}

export interface TableRowLike {
  attrs?: Record<string, any> | null;
}

export interface TableGroupRow<T> {
  __group: true;
  key: string;
  fieldKey: string;
  fieldTitle: string;
  valueLabel: string;
  count: number;
  children: Array<T | TableGroupRow<T>>;
}

export function isTableGroupRow<T>(value: T | TableGroupRow<T>): value is TableGroupRow<T> {
  return typeof value === 'object' && value !== null && (value as TableGroupRow<T>).__group === true;
}

/** Operators offered by a column filter, tailored to the field type. */
export function operatorsForColumn(type: FieldType): TableFilterOperator[] {
  if (type === 'string' || type === 'reference') {
    return ['contains', 'equals', 'notEquals', 'startsWith', 'endsWith', 'isEmpty', 'isNotEmpty'];
  }
  if (type === 'boolean' || type === 'enum') {
    return ['equals', 'notEquals', 'isEmpty', 'isNotEmpty'];
  }
  return ['equals', 'notEquals', 'gt', 'gte', 'lt', 'lte', 'isEmpty', 'isNotEmpty'];
}

/** Reads a column value from an attribute row: common columns live on the row, schema fields in `attrs`. */
export function columnValue(row: TableRowLike, key: string): unknown {
  const record = row as Record<string, any>;
  if (Object.prototype.hasOwnProperty.call(record, key) && key !== 'attrs') return record[key];
  return row.attrs?.[key];
}

/** Human-readable label for a raw value: enum title, Persian boolean, dash for blanks. */
export function displayColumnValue(meta: Pick<SearchFieldMeta, 'type' | 'enumValues'>, value: unknown): string {
  if (value === null || value === undefined || (typeof value === 'string' && value.trim() === '')) return '—';
  if (meta.type === 'boolean') return value === true || value === 'true' ? 'بله' : 'خیر';
  if (meta.type === 'enum') return meta.enumValues?.find((item) => item.code === String(value))?.title ?? String(value);
  if (typeof value === 'object') return JSON.stringify(value);
  return String(value);
}

function isEmptyValue(value: unknown): boolean {
  return value === null || value === undefined || (typeof value === 'string' && value.trim() === '');
}

function matchesColumnFilter(actual: unknown, filter: ColumnFilter, meta: SearchFieldMeta): boolean {
  if (filter.operator === 'isEmpty') return isEmptyValue(actual);
  if (filter.operator === 'isNotEmpty') return !isEmptyValue(actual);
  const expected = (filter.value ?? '').trim();
  if (expected === '') return true;
  if (filter.operator === 'notEquals' && isEmptyValue(actual)) return true;
  return matchesOperator(actual, filter.operator, expected, meta);
}

/** AND-combines all active column filters. Filters with an empty value (except empty/not-empty) are ignored. */
export function filterTableRows<T extends TableRowLike>(rows: T[], filters: ColumnFilter[], columns: TableColumnMeta[]): T[] {
  const active = filters.filter((filter) => {
    const meta = columns.find((column) => column.key === filter.key);
    if (!meta) return false;
    return filter.operator === 'isEmpty' || filter.operator === 'isNotEmpty' || (filter.value ?? '').trim() !== '';
  });
  if (active.length === 0) return rows;
  return rows.filter((row) => active.every((filter) => {
    const meta = columns.find((column) => column.key === filter.key)!;
    return matchesColumnFilter(columnValue(row, meta.valueKey ?? meta.key), filter, meta);
  }));
}

/** Distinct non-empty values of a column, sorted by their display label; used by select-style filter inputs. */
export function distinctTableValues<T extends TableRowLike>(rows: T[], meta: TableColumnMeta): { value: string; label: string; count: number }[] {
  const seen = new Map<string, { label: string; count: number }>();
  for (const row of rows) {
    const raw = columnValue(row, meta.valueKey ?? meta.key);
    if (raw === null || raw === undefined || raw === '') continue;
    const value = String(raw);
    const label = displayColumnValue(meta, raw);
    const entry = seen.get(value);
    if (entry) entry.count += 1;
    else seen.set(value, { label, count: 1 });
  }
  return [...seen.entries()]
    .map(([value, info]) => ({ value, label: info.label, count: info.count }))
    .sort((a, b) => a.label.localeCompare(b.label, 'fa', { numeric: true }));
}

/** Comparator used for column sorting; numbers numerically, booleans false<true, blanks last. */
export function compareColumnValues(meta: Pick<SearchFieldMeta, 'type' | 'enumValues'>, a: unknown, b: unknown): number {
  const aEmpty = isEmptyValue(a);
  const bEmpty = isEmptyValue(b);
  if (aEmpty && bEmpty) return 0;
  if (aEmpty) return 1;
  if (bEmpty) return -1;
  if (meta.type === 'integer' || meta.type === 'decimal') {
    const diff = Number(a) - Number(b);
    return Number.isNaN(diff) ? 0 : diff;
  }
  if (typeof a === 'boolean' || typeof b === 'boolean') {
    return Number(a === true || a === 'true') - Number(b === true || b === 'true');
  }
  return displayColumnValue(meta, a).localeCompare(displayColumnValue(meta, b), 'fa', { numeric: true });
}

/**
 * Builds a nested tree of group nodes (in the order of `groupKeys`) whose leaves are the original rows.
 * With no group keys the rows are returned unchanged. Groups are sorted by their display label.
 */
export function groupTableRows<T extends TableRowLike>(rows: T[], groupKeys: string[], columns: TableColumnMeta[]): Array<T | TableGroupRow<T>> {
  const metas = groupKeys.map((key) => columns.find((column) => column.key === key)).filter((meta): meta is TableColumnMeta => !!meta);
  if (metas.length === 0) return rows;
  const build = (items: T[], depth: number, parentKey: string): Array<T | TableGroupRow<T>> => {
    if (depth >= metas.length) return items;
    const meta = metas[depth];
    const buckets = new Map<string, { label: string; items: T[] }>();
    for (const row of items) {
      const raw = columnValue(row, meta.valueKey ?? meta.key);
      const label = displayColumnValue(meta, raw);
      const bucketKey = isEmptyValue(raw) ? '\u0000empty' : String(raw);
      const bucket = buckets.get(bucketKey);
      if (bucket) bucket.items.push(row);
      else buckets.set(bucketKey, { label, items: [row] });
    }
    return [...buckets.entries()]
      .sort((a, b) => a[1].label.localeCompare(b[1].label, 'fa', { numeric: true }))
      .map(([bucketKey, bucket]) => {
        const key = `${parentKey}/${depth}:${meta.key}=${bucketKey}`;
        return {
          __group: true as const,
          key,
          fieldKey: meta.key,
          fieldTitle: meta.title,
          valueLabel: bucket.label,
          count: bucket.items.length,
          children: build(bucket.items, depth + 1, key),
        };
      });
  };
  return build(rows, 0, 'g');
}
