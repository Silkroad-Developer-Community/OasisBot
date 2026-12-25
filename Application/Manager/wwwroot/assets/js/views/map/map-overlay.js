import {
  mapToScreen,
  getPixelsPerMapUnit,
  getViewportRect,
  toMapPoint
} from './map-camera.js';
import { isEntityFilterEnabled } from './map-scene.js';

const LABEL_COLORS = {
  entity: '#e8eef6',
  party: '#b7f7be',
  local: '#ffd2a6',
  training: '#ffdf99'
};

export class MapLabelOverlay {
  constructor(canvas, viewport) {
    this.canvas = canvas;
    this.viewport = viewport;
    this.ctx = canvas?.getContext('2d') || null;
    this.lastWidth = 0;
    this.lastHeight = 0;
    this.lastDpr = 0;
  }

  resize() {
    if (!this.canvas || !this.ctx) return null;
    const rect = getViewportRect(this.viewport);
    if (rect.width <= 0 || rect.height <= 0) return null;
    const dpr = Math.max(1, window.devicePixelRatio || 1);
    const width = Math.round(rect.width * dpr);
    const height = Math.round(rect.height * dpr);
    if (this.lastWidth !== width || this.lastHeight !== height || this.lastDpr !== dpr) {
      this.canvas.width = width;
      this.canvas.height = height;
      this.canvas.style.width = `${rect.width}px`;
      this.canvas.style.height = `${rect.height}px`;
      this.lastWidth = width;
      this.lastHeight = height;
      this.lastDpr = dpr;
    }
    this.ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    return rect;
  }

  draw(state) {
    if (!this.ctx || !state?.view) return;
    const rect = this.resize();
    if (!rect) return;
    const ctx = this.ctx;
    ctx.clearRect(0, 0, rect.width, rect.height);
    if (!state.showLabels) return;
    if (state.view.zoom < 0.5) return;

    const view = state.view;
    const project = (mapX, mapY) => {
      const screen = mapToScreen(mapX, mapY, view, this.viewport);
      return { x: screen.x - rect.left, y: screen.y - rect.top };
    };
    const isVisible = (x, y, margin = 32) =>
      x >= -margin && y >= -margin && x <= rect.width + margin && y <= rect.height + margin;
    const drawLabel = (text, x, y, { color = LABEL_COLORS.entity, fontSize = 10, weight = 600 } = {}) => {
      if (!text || !isVisible(x, y)) return;
      ctx.font = `${weight} ${fontSize}px sans-serif`;
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';
      ctx.lineJoin = 'round';
      ctx.lineWidth = 3;
      ctx.strokeStyle = 'rgba(8, 13, 19, 0.9)';
      ctx.strokeText(text, x, y);
      ctx.fillStyle = color;
      ctx.fillText(text, x, y);
    };

    const player = state.player;
    const filters = state.filters || {};

    if (player) {
      const playerName = String(player.name || '').toLowerCase();
      const isDungeon = Boolean(state.isDungeon);
      const currentRegion = Number(player.region) || 0;
      const partyNames = new Set();

      if (filters.party !== false) {
        for (const member of state.partyMembers || []) {
          if (!member || member.isSelf) continue;
          const name = String(member.name || 'Party member');
          if (playerName && name.toLowerCase() === playerName) continue;
          if (isDungeon && Number(member.region) !== currentRegion) continue;
          partyNames.add(name.toLowerCase());
          const mapped = toMapPoint(member.x, member.y);
          const point = project(mapped.x, mapped.y);
          drawLabel(
            member.isLeader ? `${name} (leader)` : name,
            point.x,
            point.y - 14,
            { color: LABEL_COLORS.party }
          );
        }
      }

      if (filters.local !== false) {
        for (const local of state.localPlayers || []) {
          if (!local) continue;
          if (isDungeon && Number(local.region) !== currentRegion) continue;
          const name = String(local.name || 'Local player');
          const key = name.toLowerCase();
          if (playerName && key === playerName) continue;
          if (partyNames.has(key)) continue;
          const mapped = toMapPoint(local.x, local.y);
          const point = project(mapped.x, mapped.y);
          drawLabel(name, point.x, point.y - 14, { color: LABEL_COLORS.local });
        }
      }

      for (const entity of state.entities || []) {
        if (!isEntityFilterEnabled(entity, filters)) continue;
        if (!entity.name) continue;
        const mapped = toMapPoint(entity.x, entity.y);
        const point = project(mapped.x, mapped.y);
        drawLabel(entity.name, point.x, point.y - 14, { fontSize: 10 });
      }

      if (player.name) {
        const mapped = toMapPoint(player.x, player.y);
        const point = project(mapped.x, mapped.y);
        drawLabel(player.name, point.x, point.y + 22, { fontSize: 11 });
      }
    }

    if (state.trainingArea) {
      const center = toMapPoint(state.trainingArea.x, state.trainingArea.y);
      const point = project(center.x, center.y);
      const pxPerMap = getPixelsPerMapUnit(view, this.viewport);
      const radiusPx = Math.max(1, state.trainingArea.radius) * pxPerMap;
      drawLabel(
        `${state.trainingArea.name || 'Training area'} · r${state.trainingArea.radius}`,
        point.x,
        point.y - radiusPx - 6,
        { color: LABEL_COLORS.training, fontSize: 11, weight: 650 }
      );
    }
  }
}
