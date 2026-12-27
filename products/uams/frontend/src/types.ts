export type Row = Record<string, any>;

export interface Meta {
  organizationName: string;
  version: string;
  versionNotes: string;
  logoUrl: string;
  defaultSubsystemCode: string;
  requireTwoFactor: boolean;
  manualAccessUpdate: boolean;
  enableOrganizationalAccounts: boolean;
  enableEditorWorkspace: boolean;
  enableActivityStructureTransfer: boolean;
  enableUserActivityLogging: boolean;
  showErrorReports: boolean;
  enableWindowsWorkstationAccountOption?: boolean;
}

export interface Me {
  userId: string;
  username: string;
  displayName: string;
  subsystemId: string;
  subsystemCode: string;
  subsystemTitle: string;
  isSuperAdmin: boolean;
  isEditor: boolean;
  accountType: string;
  phoneNumber?: string | null;
  expiresAtUtc?: string | null;
  isManager: boolean;
  managedSubsystems: { id: string; title: string }[];
  sessionId: string;
  sessionSubsystemId: string;
  firstLoginAtUtc?: string | null;
  lastLoginAtUtc?: string | null;
  sessionExpiresAtUtc?: string | null;
  idleTimeoutMinutes: number;
  manualAccessUpdate: boolean;
  requireTwoFactor: boolean;
  versionNotes: string;
  canChangeOwnPassword: boolean;
}

export interface MenuActivity {
  id: string;
  parentId?: string | null;
  code: string;
  title: string;
  category?: string | null;
  sortOrder: number;
}

export interface MenuResponse {
  accessVersion: number;
  subsystem: { id: string; code: string; title: string };
  visibleActivities: MenuActivity[];
}

export interface PageResult<T = Row> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

export interface SubsystemLookup {
  id: string;
  code: string;
  title: string;
  requiresEditor?: boolean;
}

export interface LookupItem {
  id: string;
  nameFa?: string;
  nameEn?: string;
  title?: string;
  displayName?: string;
  username?: string;
  subsystemId?: string;
  requiresEditor?: boolean;
}
