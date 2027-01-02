import { mapToScreen, getPixelsPerMapUnit, getViewportRect, toMapPoint } from './map-camera.js';
import { getEntityRenderPoint, isEntityFilterEnabled } from './map-scene.js';

const LABEL_COLORS = {
  entity: '#e8eef6',
  party: '#b7f7be',
  local: '#ffd2a6',
  training: '#ffdf99',
  activity: '#ffd166'
};

const BAR_WIDTH = 26;
const BAR_HEIGHT = 3;
const BAR_GAP = 2;
const ACTIVITY_LIFT = 30;
const CAST_ACTIVITY_MS = 1900;
const ITEM_ACTIVITY_MS = 1500;

export class MapLabelOverlay {
  constructor(canvas, viewport) {
    this.canvas = canvas;
    this.viewport = viewport;
    this.ctx = canvas?.getContext('2d') || null;
    this.lastWidth = 0;
    this.lastHeight = 0;
    this.lastDpr = 0;
    this.activities = new Map();
  }

  isAnimating() {
    return this.activities.size > 0;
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
    if (state.view.zoom < 0.5) {
      this.activities.clear();
      return;
    }
    const showLabels = Boolean(state.showLabels);
    const now = performance.now();
    const seenActivityKeys = new Set();

    const view = state.view;
    const pxPerMap = getPixelsPerMapUnit(view, this.viewport);
    const project = (mapX, mapY) => {
      const screen = mapToScreen(mapX, mapY, view, this.viewport);
      return { x: screen.x - rect.left, y: screen.y - rect.top };
    };
    const isVisible = (x, y, margin = 32) => x >= -margin && y >= -margin && x <= rect.width + margin && y <= rect.height + margin;

    const shorten = (text, max = 30) => {
      const value = String(text || '');
      return value.length > max ? `${value.slice(0, max - 1)}…` : value;
    };

    const drawLabel = (text, x, y, { color = LABEL_COLORS.entity, fontSize = 10, weight = 600, alpha = 1 } = {}) => {
      if (!showLabels || !text || alpha <= 0 || !isVisible(x, y)) return;
      text = shorten(text);
      ctx.save();
      ctx.globalAlpha = alpha;
      ctx.font = `${weight} ${fontSize}px sans-serif`;
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';
      ctx.lineJoin = 'round';
      ctx.lineWidth = 3;
      ctx.strokeStyle = 'rgba(8, 13, 19, 0.9)';
      ctx.strokeText(text, x, y);
      ctx.fillStyle = color;
      ctx.fillText(text, x, y);
      ctx.restore();
    };

    const drawActivity = (key, text, id, x, baseY) => {
      seenActivityKeys.add(key);
      const idValue = Number(id) || 0;
      let entry = this.activities.get(key);
      if (text && (!entry || entry.text !== text || (idValue && entry.id !== idValue))) {
        entry = {
          text,
          id: idValue,
          startAt: now,
          duration: text.startsWith('Using ') ? ITEM_ACTIVITY_MS : CAST_ACTIVITY_MS
        };
        this.activities.set(key, entry);
      }
      if (!entry) return;
      const elapsed = now - entry.startAt;
      if (elapsed >= entry.duration) {
        this.activities.delete(key);
        return;
      }
      const progress = Math.max(0, elapsed / entry.duration);
      const lift = progress * ACTIVITY_LIFT;
      const alpha = 1 - progress * progress;
      drawLabel(entry.text, x, baseY - lift, {
        color: LABEL_COLORS.activity,
        fontSize: 10,
        weight: 650,
        alpha
      });
    };

    const drawBar = (x, y, ratio, color) => {
      const clamped = Math.max(0, Math.min(1, Number(ratio) || 0));
      const left = Math.round(x - BAR_WIDTH / 2);
      ctx.fillStyle = 'rgba(8, 13, 19, 0.85)';
      ctx.fillRect(left - 1, Math.round(y) - 1, BAR_WIDTH + 2, BAR_HEIGHT + 2);
      ctx.fillStyle = 'rgba(38, 48, 58, 0.95)';
      ctx.fillRect(left, Math.round(y), BAR_WIDTH, BAR_HEIGHT);
      if (clamped > 0) {
        ctx.fillStyle = color;
        ctx.fillRect(left, Math.round(y), BAR_WIDTH * clamped, BAR_HEIGHT);
      }
    };

    /** Draws HP (and optionally MP) above a marker. Returns the offset to place a label above the bars. */
    const drawBars = (x, y, hpRatio, mpRatio) => {
      if (!isVisible(x, y, BAR_WIDTH)) return 0;
      const hasHp = Number.isFinite(hpRatio);
      const hasMp = Number.isFinite(mpRatio);
      if (!hasHp && !hasMp) return 0;
      const bars = [];
      if (hasHp) bars.push({ ratio: hpRatio, color: hpRatio <= 0.25 ? '#ff6b61' : '#7ee787' });
      if (hasMp) bars.push({ ratio: mpRatio, color: '#58a6ff' });
      const totalHeight = bars.length * BAR_HEIGHT + (bars.length - 1) * BAR_GAP;
      let top = y - totalHeight;
      for (const bar of bars) {
        drawBar(x, top, bar.ratio, bar.color);
        top += BAR_HEIGHT + BAR_GAP;
      }
      return totalHeight;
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
          const barHeight = drawBars(point.x, point.y - 14, Number(member.hpPercent) / 100, Number(member.mpPercent) / 100);
          const labelY = point.y - 14 - barHeight - 7;
          drawLabel(member.isLeader ? `${name} (leader)` : name, point.x, labelY, { color: LABEL_COLORS.party });
          drawActivity(`party:${member.uniqueId || name}`, member.activity, member.activityId, point.x, labelY - 12);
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
          drawActivity(`local:${local.uniqueId || name}`, local.activity, local.activityId, point.x, point.y - 26);
        }
      }

      for (const entity of state.entities || []) {
        if (!isEntityFilterEnabled(entity, filters)) continue;
        const mapped = getEntityRenderPoint(entity, state, pxPerMap, player);
        const point = project(mapped.x, mapped.y);
        let barHeight = 0;
        if (Number(entity.maxHp) > 0) {
          barHeight = drawBars(point.x, point.y - 14, Number(entity.hp) / Number(entity.maxHp), NaN);
        }
        const labelY = point.y - 14 - barHeight - 7;
        if (entity.name) drawLabel(entity.name, point.x, labelY, { fontSize: 10 });
        drawActivity(`entity:${entity.category}:${entity.uid}`, entity.activity, entity.activityId, point.x, labelY - (entity.name ? 12 : 0));
      }

      {
        const mapped = toMapPoint(player.x, player.y);
        const point = project(mapped.x, mapped.y);
        const hpRatio = Number(player.maxHp) > 0 ? Number(player.hp) / Number(player.maxHp) : NaN;
        const mpRatio = Number(player.maxMp) > 0 ? Number(player.mp) / Number(player.maxMp) : NaN;
        const barHeight = drawBars(point.x, point.y - 17, hpRatio, mpRatio);
        drawActivity(`player:${player.uid || 'self'}`, player.activity, player.activityId, point.x, point.y - 17 - barHeight - 8);
        if (player.name) drawLabel(player.name, point.x, point.y + 22, { fontSize: 11 });
      }
    }

    if (state.trainingArea) {
      const center = toMapPoint(state.trainingArea.x, state.trainingArea.y);
      const point = project(center.x, center.y);
      const pxPerMap = getPixelsPerMapUnit(view, this.viewport);
      const radiusPx = Math.max(1, state.trainingArea.radius) * pxPerMap;
      drawLabel(`${state.trainingArea.name || 'Training area'} · r${state.trainingArea.radius}`, point.x, point.y - radiusPx - 6, { color: LABEL_COLORS.training, fontSize: 11, weight: 650 });
    }

    if (state.pathfinder) {
      for (const [slot, node, color] of [
        ['A', state.pathfinder.a, '#9ff0a8'],
        ['B', state.pathfinder.b, '#ffc58a']
      ]) {
        if (!node) continue;
        const mapped = toMapPoint(node.x, node.y);
        const point = project(mapped.x, mapped.y);
        const active = Boolean(state.pathfinder.enabled) && state.pathfinder.activeNode === slot.toLowerCase();
        drawLabel(slot, point.x, point.y - 18, {
          color: active ? '#ffe58a' : color,
          fontSize: 11,
          weight: 750
        });
      }
    }

    for (const key of Array.from(this.activities.keys())) {
      if (!seenActivityKeys.has(key)) this.activities.delete(key);
    }
  }
}
