import { api } from '../../api.js';

export function getEntityKey(entity) {
  return `${entity.category}:${entity.uid}`;
}

export function normalizePlayer(rawPlayer) {
  if (!rawPlayer) return null;
  return {
    ...rawPlayer,
    uid: Number(rawPlayer.uid || 0),
    name: rawPlayer.name || '',
    activity: rawPlayer.activity || '',
    activityId: Number(rawPlayer.activityId || 0),
    x: Number(rawPlayer.x || 0),
    y: Number(rawPlayer.y || 0),
    z: Number(rawPlayer.z || 0),
    region: Number(rawPlayer.region || 0),
    regionName: rawPlayer.regionName || `Region ${rawPlayer.region || 0}`,
    sectorX: Number(rawPlayer.sectorX || 0),
    sectorY: Number(rawPlayer.sectorY || 0),
    level: Number(rawPlayer.level || 0),
    hp: Number(rawPlayer.hp || 0),
    maxHp: Number(rawPlayer.maxHp || 0),
    mp: Number(rawPlayer.mp || 0),
    maxMp: Number(rawPlayer.maxMp || 0),
    angle: Number(rawPlayer.angle || 0),
    moving: Boolean(rawPlayer.moving),
    inAction: Boolean(rawPlayer.inAction),
    destination: rawPlayer.destination
      ? {
          x: Number(rawPlayer.destination.x || 0),
          y: Number(rawPlayer.destination.y || 0),
          region: Number(rawPlayer.destination.region || 0)
        }
      : null,
    targetId: Number(rawPlayer.targetId || 0),
    details: rawPlayer.details || null
  };
}

export function normalizeEntities(rawEntities, currentPlayer, getNpcServicesForCode = () => []) {
  const list = Array.isArray(rawEntities) ? rawEntities : [];
  return list
    .filter((entity) => entity && entity.uid)
    .map((entity) => {
      const links = Array.isArray(entity.links) ? entity.links.filter((link) => link && link.targetId !== 0) : [];
      const category =
        entity.category === 'player'
          ? 'player'
          : entity.category === 'item'
            ? 'item'
            : entity.category === 'cos'
              ? 'cos'
              : entity.category === 'teleporter' || links.length > 0
                ? 'teleporter'
                : entity.category === 'monster'
                  ? 'monster'
                  : 'npc';
      const normalized = {
        ...entity,
        uid: Number(entity.uid),
        category,
        name: entity.name || `Entity ${entity.uid}`,
        activity: entity.activity || '',
        activityId: Number(entity.activityId || 0),
        servername: entity.servername || '',
        model: Number(entity.model || 0),
        x: Number(entity.x || 0),
        y: Number(entity.y || 0),
        z: Number(entity.z || 0),
        region: Number(entity.region || 0),
        sectorX: Number(entity.sectorX || 0),
        sectorY: Number(entity.sectorY || 0),
        level: Number(entity.level || 0),
        hp: Number(entity.hp || 0),
        maxHp: Number(entity.maxHp || 0),
        rarity: entity.rarity || '',
        isUnique: Boolean(entity.isUnique),
        isMount: Boolean(entity.isMount),
        role: entity.role || '',
        targetId: Number(entity.targetId || 0),
        attackingPlayer: Boolean(entity.attackingPlayer),
        lifeState: entity.lifeState || '',
        motionState: entity.motionState || '',
        bodyState: entity.bodyState || '',
        battleState: entity.battleState || '',
        badEffect: entity.badEffect || '',
        actualSpeed: Number(entity.actualSpeed || 0),
        moving: Boolean(entity.moving),
        hasDestination: Boolean(entity.hasDestination),
        race: entity.race || '',
        gender: entity.gender || '',
        guildName: entity.guildName || '',
        links,
        services: getNpcServicesForCode(entity.servername || ''),
        distance: 0
      };
      if (currentPlayer) {
        normalized.distance = Math.hypot(normalized.x - currentPlayer.x, normalized.y - currentPlayer.y);
      }
      return normalized;
    });
}

export function normalizePartyMembers(rawMembers) {
  return Array.isArray(rawMembers)
    ? rawMembers
        .filter((member) => member && member.name && Number.isFinite(Number(member.x)) && Number.isFinite(Number(member.y)))
        .map((member) => ({
          ...member,
          memberId: Number(member.memberId || 0),
          uniqueId: Number(member.uniqueId || 0),
          name: member.name || '',
          level: Number(member.level || 0),
          x: Number(member.x || 0),
          y: Number(member.y || 0),
          z: Number(member.z || 0),
          region: Number(member.region || 0),
          regionName: member.regionName || '',
          isLeader: Boolean(member.isLeader),
          isSelf: Boolean(member.isSelf),
          activity: member.activity || '',
          activityId: Number(member.activityId || 0),
          hpPercent: Number(member.hpPercent || 0),
          mpPercent: Number(member.mpPercent || 0),
          spawned: Boolean(member.spawned)
        }))
    : [];
}

export function normalizeLocalPlayers(rawPlayers) {
  const list = Array.isArray(rawPlayers) ? rawPlayers : [];
  return list
    .filter((item) => item && item.name)
    .map((item) => ({
      ...item,
      profile: item.profile || '',
      sessionId: item.sessionId || '',
      name: item.name || '',
      uniqueId: Number(item.uniqueId || 0),
      level: Number(item.level || 0),
      race: item.race || '',
      serverName: item.serverName || '',
      x: Number(item.x || 0),
      y: Number(item.y || 0),
      z: Number(item.z || 0),
      region: Number(item.region || 0),
      inParty: Boolean(item.inParty),
      details: item.details || null
    }))
    .filter((item) => Number.isFinite(item.x) && Number.isFinite(item.y) && item.region !== 0);
}

export function normalizeTrainingArea(rawArea) {
  if (!rawArea) return null;
  return {
    name: rawArea.name || '',
    x: Number(rawArea.x || 0),
    y: Number(rawArea.y || 0),
    z: Number(rawArea.z || 0),
    region: Number(rawArea.region || 0),
    radius: Number(rawArea.radius || 0)
  };
}

export function normalizeScriptRoute(rawRoute, scriptRunning) {
  return scriptRunning && Array.isArray(rawRoute)
    ? rawRoute
        .filter((point) => point && Number.isFinite(Number(point.x)) && Number.isFinite(Number(point.y)))
        .map((point) => ({
          x: Number(point.x),
          y: Number(point.y),
          z: Number(point.z || 0),
          region: Number(point.region || 0)
        }))
    : [];
}

/**
 * Applies a future IPC delta to a snapshot without touching camera/caches/hit-testing.
 * Delta shape:
 * {
 *   sequence,
 *   upserts: [entity], removes: [{category, uid}],
 *   playerPatch, partyMembers, localPlayers,
 *   trainingArea, scriptRoute, scriptRunning,
 *   routePatch, navmeshInvalidation
 * }
 */
export function applyMapDelta(snapshot, delta) {
  if (!snapshot || !delta) return snapshot;
  if (delta.sequence !== undefined && snapshot.sequence !== undefined && Number(delta.sequence) <= Number(snapshot.sequence)) {
    return snapshot;
  }
  const next = { ...snapshot };
  if (delta.sequence !== undefined) next.sequence = Number(delta.sequence);
  next.timestamp = delta.timestamp || Date.now();

  if (delta.playerPatch && snapshot.player) {
    next.player = normalizePlayer({ ...snapshot.player, ...delta.playerPatch });
  } else if (delta.player) {
    next.player = normalizePlayer(delta.player);
  }

  if (Array.isArray(delta.removes) || Array.isArray(delta.upserts)) {
    const map = new Map((snapshot.entities || []).map((entity) => [getEntityKey(entity), entity]));
    for (const remove of delta.removes || []) {
      if (!remove) continue;
      if (remove.key) map.delete(remove.key);
      else if (remove.category && remove.uid !== undefined) {
        map.delete(`${remove.category}:${remove.uid}`);
      }
    }
    for (const upsert of delta.upserts || []) {
      if (!upsert) continue;
      const [normalized] = normalizeEntities([upsert], next.player || snapshot.player);
      if (!normalized) continue;
      map.set(getEntityKey(normalized), normalized);
    }
    next.entities = Array.from(map.values());
  }

  if (Array.isArray(delta.partyMembers)) {
    next.partyMembers = normalizePartyMembers(delta.partyMembers);
  }
  if (Array.isArray(delta.localPlayers)) {
    next.localPlayers = normalizeLocalPlayers(delta.localPlayers);
  }
  if (delta.trainingArea !== undefined) {
    next.trainingArea = normalizeTrainingArea(delta.trainingArea);
  }
  if (delta.scriptRoute !== undefined || delta.scriptRunning !== undefined) {
    next.scriptRunning = delta.scriptRunning !== undefined ? Boolean(delta.scriptRunning) : snapshot.scriptRunning;
    next.scriptRoute = normalizeScriptRoute(delta.scriptRoute !== undefined ? delta.scriptRoute : snapshot.scriptRoute, next.scriptRunning);
  }
  if (delta.routePatch !== undefined) {
    next.activeRoute = delta.routePatch;
  }
  if (delta.navmesh) {
    next.navmeshObjects = delta.navmesh.objects || [];
    next.navmeshEdges = delta.navmesh.edges || [];
  } else if (delta.navmeshInvalidation) {
    next.navmeshObjects = [];
    next.navmeshEdges = [];
    next.navmeshInvalidation = true;
  }
  if (delta.region) {
    next.region = { ...(snapshot.region || {}), ...delta.region };
  }
  return next;
}

/**
 * Map data source contract. The HTTP implementation talks to the Manager API;
 * a future WebView/Named Pipe IPC adapter can implement the same methods and
 * push deltas through handlers.onDelta.
 */
export function createHttpMapDataSource() {
  let connectedProfile = '';
  let handlers = {};

  const prefix = (profile = connectedProfile) => `/v1/profiles/${encodeURIComponent(profile)}/map`;

  return {
    connect(profile, nextHandlers = {}) {
      connectedProfile = profile || '';
      handlers = nextHandlers || {};
    },
    disconnect() {
      connectedProfile = '';
      handlers = {};
    },
    get profile() {
      return connectedProfile;
    },
    subscribeDeltas(onDelta) {
      handlers = { ...handlers, onDelta };
      return () => {
        if (handlers.onDelta === onDelta) handlers = { ...handlers, onDelta: null };
      };
    },
    requestState(profile = connectedProfile) {
      return api(`${prefix(profile)}`);
    },
    requestStaticPoints(profile = connectedProfile) {
      return api(`/v1/profiles/${encodeURIComponent(profile)}/map/static-points`, {
        cache: 'no-store'
      });
    },
    requestDungeonLayers(profile = connectedProfile) {
      return api(`/v1/profiles/${encodeURIComponent(profile)}/map/dungeons`, {
        cache: 'no-store'
      });
    },
    requestPlayerDetails(profile = connectedProfile) {
      return api(`/v1/profiles/${encodeURIComponent(profile)}/map/player-details`);
    },
    async requestEntityDetails(entity, profile = connectedProfile) {
      if (!entity) return null;
      if (!profile || Number(entity.uid) <= 0) return entity;
      return await api(`/v1/profiles/${encodeURIComponent(profile)}/map/entity/${Number(entity.uid)}`);
    },
    requestPath(target, noTeleport = false, profile = connectedProfile) {
      return api(`${prefix(profile)}/path`, {
        method: 'POST',
        body: JSON.stringify({
          x: target.x,
          y: target.y,
          region: target.region,
          noTeleport
        })
      });
    },
    requestNavPath(target, profile = connectedProfile, start = null) {
      const body = {
        x: target.x,
        y: target.y,
        region: target.region
      };
      if (start) {
        body.startX = start.x;
        body.startY = start.y;
        body.startRegion = start.region;
      }
      return api(`${prefix(profile)}/navpath`, {
        method: 'POST',
        body: JSON.stringify(body)
      });
    },
    requestNavigationPath(start, target, profile = connectedProfile) {
      return api('/v1/navigation/path', {
        method: 'POST',
        body: JSON.stringify({
          profile,
          start: {
            x: Number(start?.x) || 0,
            y: Number(start?.y) || 0,
            z: Number(start?.z) || 0,
            region: Number(start?.region) || 0
          },
          target: {
            x: Number(target?.x) || 0,
            y: Number(target?.y) || 0,
            z: Number(target?.z) || 0,
            region: Number(target?.region) || 0
          },
          allowTeleport: true
        })
      });
    },
    requestMove(target, mode = 'direct', profile = connectedProfile) {
      return api(`${prefix(profile)}/move`, {
        method: 'POST',
        body: JSON.stringify({
          x: target.x,
          y: target.y,
          region: target.region,
          mode
        })
      });
    },
    requestStop(profile = connectedProfile) {
      return api(`${prefix(profile)}/stop`, {
        method: 'POST',
        body: JSON.stringify({})
      });
    },
    requestReturnPoint(point, profile = connectedProfile) {
      return api(`${prefix(profile)}/return-point`, {
        method: 'POST',
        body: JSON.stringify({ id: point.returnPointId })
      });
    },
    requestSetReturnPoint(entity, profile = connectedProfile) {
      return api(`${prefix(profile)}/set-return-point`, {
        method: 'POST',
        body: JSON.stringify({ npcUid: Math.trunc(Number(entity.uid)) })
      });
    },
    requestTeleport(npc, link, profile = connectedProfile) {
      return api(`${prefix(profile)}/teleport`, {
        method: 'POST',
        body: JSON.stringify({
          npcUid: npc.uid,
          targetId: link.targetId
        })
      });
    },
    requestTrainingArea(x, y, region, name = '', profile = connectedProfile) {
      return api(`${prefix(profile)}/training-area`, {
        method: 'POST',
        body: JSON.stringify({ x, y, region, name })
      });
    },
    requestNavmesh(x, y, radius, profile = connectedProfile, context = {}) {
      return api(`${prefix(profile)}/navmesh`, {
        method: 'POST',
        body: JSON.stringify({
          x,
          y,
          radius,
          isDungeon: Boolean(context.isDungeon),
          region: Number(context.region) || 0,
          floorName: context.floorName || ''
        })
      });
    },
    requestNpcOpen(code, service, profile = connectedProfile) {
      return api(`${prefix(profile)}/npc-open`, {
        method: 'POST',
        body: JSON.stringify({ code, service })
      });
    },
    requestNpcShop(code, profile = connectedProfile) {
      return api(`${prefix(profile)}/npc-shop/${encodeURIComponent(code)}`);
    },
    requestNpcBuy(code, tab, slot, amount, profile = connectedProfile) {
      return api(`${prefix(profile)}/npc-buy`, {
        method: 'POST',
        body: JSON.stringify({ code, tab, slot, amount })
      });
    },
    requestNpcStorage(code, direction, sourceSlot, profile = connectedProfile) {
      return api(`${prefix(profile)}/npc-storage`, {
        method: 'POST',
        body: JSON.stringify({ code, direction, sourceSlot })
      });
    }
  };
}
