import { create } from 'zustand';
import { sendMapCommand } from './mapBus';

export type ToolKey =
  | 'layers' | 'print' | 'measurement' | 'symbology' | 'tooltip' | 'labeling' | 'search' | 'spatialEntry' | 'external' | 'reports'
  | 'workbench' | 'disaReport' | 'disaReportPost' | 'tree' | 'serviceCollection' | 'tracking' | 'mobileImport' | 'mobileHistory'
  | 'invoice' | 'updateGis' | 'reportsV2' | 'incident' | 'serviceReport' | 'defectiveness' | 'exportMobile' | 'basemap' | 'profiles';

interface WorkspaceState {
  activeTool: ToolKey | null;
  launcherGroup: 'pm' | 'sama' | null;
  windowMaximized: boolean;
  openTool: (key: ToolKey) => void;
  closeTool: () => void;
  toggleGroup: (group: 'pm' | 'sama') => void;
  closeGroup: () => void;
  setMaximized: (value: boolean) => void;
}

const MAP_NATIVE: Partial<Record<ToolKey, Parameters<typeof sendMapCommand>[0]>> = {
  layers: { type: 'open-panel', panel: 'layers' },
  print: { type: 'open-panel', panel: 'print' },
  symbology: { type: 'open-panel', panel: 'thematic' },
  search: { type: 'open-panel', panel: 'search' },
  external: { type: 'open-panel', panel: 'external' },
  profiles: { type: 'open-panel', panel: 'profiles' },
  basemap: { type: 'open-panel', panel: 'basemap' },
  spatialEntry: { type: 'open-bottom', tab: 'entry' },
};

export const useWorkspaceStore = create<WorkspaceState>((set, get) => ({
  activeTool: null,
  launcherGroup: null,
  windowMaximized: false,
  openTool: (key) => {
    set({ launcherGroup: null, windowMaximized: false });
    const native = MAP_NATIVE[key];
    if (native) {
      set({ activeTool: null });
      sendMapCommand({ type: 'close-overlays' });
      window.setTimeout(() => sendMapCommand(native), 30);
      return;
    }
    set((state) => ({ activeTool: state.activeTool === key ? null : key }));
  },
  closeTool: () => set({ activeTool: null, windowMaximized: false }),
  toggleGroup: (group) => set((state) => ({ launcherGroup: state.launcherGroup === group ? null : group })),
  closeGroup: () => set({ launcherGroup: null }),
  setMaximized: (value) => set({ windowMaximized: value }),
}));
