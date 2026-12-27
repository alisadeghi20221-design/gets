import { create } from 'zustand';

interface UiState {
  versionOpen: boolean;
  setVersionOpen: (open: boolean) => void;
}

export const useUiStore = create<UiState>((set) => ({
  versionOpen: false,
  setVersionOpen: (open) => set({ versionOpen: open }),
}));
