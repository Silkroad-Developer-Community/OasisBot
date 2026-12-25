import { api, saveProfileConfig } from '../../api.js';
import { state, findClientForProfile, findSessionForProfile } from '../../state.js';
import { toMapPoint, distance } from './map-camera.js';

export function createMapActions({ dataSource, ctx }) {
  function getMoveProfiles() {
    const active = state.selectedProfile;
    if (!active) return { profiles: [], skipped: 0 };

    const activeLower = active.toLowerCase();
    const client = findClientForProfile(active);
    const selected = new Set(
      [active, ...(state.selectedProfiles || [])]
        .filter(Boolean)
        .map((profile) => String(profile).toLowerCase())
    );
    const candidates = (client?.profiles || [active]).filter((profile) =>
      selected.has(profile.toLowerCase())
    );
    if (!candidates.some((profile) => profile.toLowerCase() === activeLower))
      candidates.unshift(active);

    const profiles = candidates.filter(
      (profile) =>
        profile.toLowerCase() === activeLower || findSessionForProfile(profile)
    );
    return { profiles, skipped: candidates.length - profiles.length };
  }

  function setStatus(text, sticky = false) {
    ctx.setStatus(text, sticky);
  }

  async function moveDirect(
    target,
    profile = state.selectedProfile,
    {
      updateView = profile.toLowerCase() === state.selectedProfile.toLowerCase(),
      notify = updateView
    } = {}
  ) {
    try {
      await dataSource.requestMove(target, 'direct', profile);
    } catch (error) {
      throw new Error(error.message || 'Direct movement was rejected.');
    }

    if (updateView) {
      ctx.setActiveRoute({ type: 'direct', target });
    }
    if (notify) {
      const label = target.name ? `${target.name} ` : '';
      setStatus(
        `Moving directly to ${label}(${formatCoord(target.x)}, ${formatCoord(target.y)}) in region ${target.region}`,
        true
      );
      void ctx.fetchMapState();
    }
    return { steps: 0 };
  }

  async function moveWithNavlink(
    target,
    mode = 'navlink',
    profile = state.selectedProfile,
    {
      updateView = profile.toLowerCase() === state.selectedProfile.toLowerCase(),
      notify = updateView
    } = {}
  ) {
    const noTeleport = mode === 'no-teleport';
    let pathResponse;
    try {
      pathResponse = await dataSource.requestPath(target, noTeleport, profile);
    } catch (error) {
      throw new Error(error.message || 'Could not calculate a navlink path.');
    }

    const steps = Array.isArray(pathResponse?.data?.steps) ? pathResponse.data.steps : [];
    const points = [];
    const teleportSegments = [];
    const player = ctx.getPlayer();
    if (updateView && player) points.push(toMapPoint(player.x, player.y));
    let previousPoint = points[0] || null;
    if (updateView) {
      for (const step of steps) {
        const point = toMapPoint(step.x, step.y);
        if (step.type === 'teleport') {
          if (previousPoint) teleportSegments.push({ from: previousPoint, to: point });
        } else {
          points.push(point);
        }
        previousPoint = point;
      }
    }
    const destinationPoint = toMapPoint(target.x, target.y);
    if (
      updateView &&
      (!points.length || distance(points[points.length - 1], destinationPoint) > 0.5)
    ) {
      points.push(destinationPoint);
    }

    try {
      await dataSource.requestMove(
        target,
        noTeleport ? 'no-teleport' : 'navlink',
        profile
      );
    } catch (error) {
      if (updateView) ctx.clearRoute();
      throw new Error(error.message || 'Navlink movement was rejected.');
    }

    if (updateView) {
      ctx.setActiveRoute({
        type: 'navlink',
        target,
        points,
        teleportSegments,
        destination: destinationPoint
      });
    }
    if (notify) {
      const label = target.name ? `${target.name} ` : '';
      setStatus(
        `Following ${noTeleport ? 'walk-only ' : ''}navlink route to ${label}(${formatCoord(target.x)}, ${formatCoord(target.y)}) · ${steps.length} step${steps.length === 1 ? '' : 's'}`,
        true
      );
      void ctx.fetchMapState();
    }
    return { steps: steps.length };
  }

  async function issueMove(target, requestedMode) {
    if (!state.selectedProfile) return;
    const player = ctx.getPlayer();
    if (!player) {
      setStatus('Start a worker and connect a character before moving.', true);
      return;
    }
    ctx.clearPendingNpcAction();
    const region = target.region || player.region;
    const destination = {
      x: Number(target.x),
      y: Number(target.y),
      region,
      name: target.name || ''
    };
    if (!Number.isFinite(destination.x) || !Number.isFinite(destination.y)) return;

    const mode = requestedMode || ctx.getMovementMode();
    const { profiles, skipped } = getMoveProfiles();
    if (!profiles.length) {
      setStatus('Start a worker and connect a character before moving.', true);
      return;
    }

    const applied = [];
    const errors = [];
    let activeSteps = 0;
    for (const profile of profiles) {
      const updateView = profile.toLowerCase() === state.selectedProfile.toLowerCase();
      try {
        let result;
        if (mode === 'navlink' || mode === 'no-teleport') {
          result = await moveWithNavlink(destination, mode, profile, {
            updateView,
            notify: false
          });
        } else {
          result = await moveDirect(destination, profile, { updateView, notify: false });
        }
        applied.push(profile);
        if (updateView) activeSteps = result?.steps || 0;
      } catch (error) {
        errors.push(`${profile}: ${error.message}`);
      }
    }

    if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
      void ctx.fetchMapState();
    }

    const label = destination.name ? `${destination.name} ` : '';
    const modeLabel =
      mode === 'navlink' ? 'navlink' : mode === 'no-teleport' ? 'walk-only navlink' : 'direct';
    if (profiles.length === 1 && applied.length === 1) {
      if (mode === 'navlink' || mode === 'no-teleport') {
        setStatus(
          `Following ${mode === 'no-teleport' ? 'walk-only ' : ''}navlink route to ${label}(${formatCoord(destination.x)}, ${formatCoord(destination.y)}) · ${activeSteps} step${activeSteps === 1 ? '' : 's'}`,
          true
        );
      } else {
        setStatus(
          `Moving directly to ${label}(${formatCoord(destination.x)}, ${formatCoord(destination.y)}) in region ${destination.region}`,
          true
        );
      }
      return;
    }

    if (applied.length) {
      const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
      const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
      setStatus(
        `Moving ${applied.length} profile${applied.length === 1 ? '' : 's'} ${modeLabel} to ${label}(${formatCoord(destination.x)}, ${formatCoord(destination.y)}) in region ${destination.region}${skippedText}${errorText}`,
        true
      );
      return;
    }

    setStatus(errors.join('; ') || 'Movement failed.', true);
  }

  async function moveToTargetWithRoute(target, profile = state.selectedProfile) {
    if (!profile || !target) {
      throw new Error('A target and profile are required to start movement.');
    }
    const destination = {
      x: Number(target.x),
      y: Number(target.y),
      region: Number(target.region) || 0,
      name: target.name || ''
    };
    if (
      !Number.isFinite(destination.x) ||
      !Number.isFinite(destination.y) ||
      destination.region <= 0
    ) {
      throw new Error('The target has no valid map position.');
    }

    if (
      ctx.getCurrentProfile().toLowerCase() !== profile.toLowerCase() ||
      !ctx.getPlayer()
    ) {
      await ctx.refreshMap();
    }

    const result = await moveWithNavlink(destination, 'navlink', profile, {
      updateView: true,
      notify: false
    });
    const label = destination.name ? `${destination.name} ` : '';
    setStatus(
      `Following navlink route to ${label}(${formatCoord(destination.x)}, ${formatCoord(destination.y)}) · ${result.steps} step${result.steps === 1 ? '' : 's'}`,
      true
    );
    return result;
  }

  async function setReverseScrollPoint(point) {
    const profile = state.selectedProfile;
    if (!profile || !point?.returnPointId) return;
    try {
      const response = await api(`/v1/profiles/${encodeURIComponent(profile)}/training`);
      const plan = response?.plan;
      if (!plan?.hasConfig) throw new Error('No character config found for this profile.');
      const request = {
        areas: plan.areas || [],
        options: {
          ...(plan.options || {}),
          useReverseScroll: true,
          reverseScrollMode: 7,
          reverseScrollTeleportId: Number(point.returnPointId)
        },
        avoidance: plan.avoidance || {
          avoidMonsters: [],
          preferMonsters: [],
          berserkMonsters: [],
          avoidMonsterCodes: [],
          preferMonsterCodes: [],
          berserkMonsterCodes: []
        },
        pickup: plan.pickup || {}
      };
      const savedPlan = await saveProfileConfig(profile, 'training', request);
      if (profile.toLowerCase() === (state.selectedProfile || '').toLowerCase()) {
        window.dispatchEvent(
          new CustomEvent('training-plan-changed', { detail: { profile, plan: savedPlan } })
        );
      }
      setStatus(
        `Reverse scroll specified point set to '${point.name}' (#${point.returnPointId}).`,
        true
      );
    } catch (error) {
      setStatus(error.message || 'Could not set reverse scroll point.', true);
    }
  }

  async function setTrainingArea(x, y, region, name = '') {
    if (!state.selectedProfile) return;
    const { profiles, skipped } = getMoveProfiles();
    if (!profiles.length) {
      setStatus('Start a worker before setting a training area.', true);
      return;
    }

    const applied = [];
    const errors = [];
    for (const profile of profiles) {
      try {
        const plan = await dataSource.requestTrainingArea(x, y, region, name, profile);
        applied.push(profile);
        window.dispatchEvent(
          new CustomEvent('training-plan-changed', { detail: { profile, plan } })
        );
      } catch (error) {
        errors.push(`${profile}: ${error.message}`);
      }
    }

    if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
      void ctx.fetchMapState();
    }

    const target = `X: ${formatCoord(x)} · Y: ${formatCoord(y)} · Region ${region}`;
    if (profiles.length === 1 && applied.length === 1) {
      setStatus(`Training area set to ${target}`, true);
      return;
    }
    if (applied.length) {
      const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
      const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
      setStatus(
        `Training area set on ${applied.length} profile${applied.length === 1 ? '' : 's'} (${target})${skippedText}${errorText}`,
        true
      );
      return;
    }
    setStatus(errors.join('; ') || 'Could not set training area.', true);
  }

  async function executeReturnPoint(point) {
    if (!state.selectedProfile || !point?.returnPointId) return;
    ctx.clearPendingNpcAction();
    const { profiles, skipped } = getMoveProfiles();
    if (!profiles.length) {
      setStatus('Start a worker before using a return point.', true);
      return;
    }

    const applied = [];
    const errors = [];
    for (const profile of profiles) {
      try {
        await dataSource.requestReturnPoint(point, profile);
        applied.push(profile);
      } catch (error) {
        errors.push(`${profile}: ${error.message}`);
      }
    }

    if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
      ctx.clearRoute();
      void ctx.fetchMapState();
    }

    if (profiles.length === 1 && applied.length === 1) {
      setStatus(`Teleport request sent to reverse return point: ${point.name}`, true);
      return;
    }
    if (applied.length) {
      const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
      const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
      setStatus(
        `Return point teleport sent on ${applied.length} profile${applied.length === 1 ? '' : 's'}: ${point.name}${skippedText}${errorText}`,
        true
      );
      return;
    }
    setStatus(errors.join('; ') || 'Return point teleport failed.', true);
  }

  async function setReturnPoint(entity) {
    if (!state.selectedProfile || !entity || Number(entity.uid) <= 0) return;
    ctx.clearPendingNpcAction();
    const { profiles, skipped } = getMoveProfiles();
    if (!profiles.length) {
      setStatus('Start a worker before setting a return point.', true);
      return;
    }

    const uid = Math.trunc(Number(entity.uid));
    const applied = [];
    const errors = [];
    for (const profile of profiles) {
      try {
        await dataSource.requestSetReturnPoint(entity, profile);
        applied.push(profile);
      } catch (error) {
        errors.push(`${profile}: ${error.message}`);
      }
    }

    const gateName = entity.name || 'Dimensional Gate';
    if (profiles.length === 1 && applied.length === 1) {
      setStatus(`Return point designated at ${gateName} · UID ${uid}`, true);
      return;
    }
    if (applied.length) {
      const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
      const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
      setStatus(
        `Return point designated on ${applied.length} profile${applied.length === 1 ? '' : 's'} at ${gateName} · UID ${uid}${skippedText}${errorText}`,
        true
      );
      return;
    }
    setStatus(errors.join('; ') || 'Could not designate return point.', true);
  }

  async function executeTeleport(npc, link) {
    if (!state.selectedProfile) return;
    ctx.clearPendingNpcAction();
    const { profiles, skipped } = getMoveProfiles();
    if (!profiles.length) {
      setStatus('Start a worker before using a teleporter.', true);
      return;
    }

    const applied = [];
    const errors = [];
    for (const profile of profiles) {
      try {
        await dataSource.requestTeleport(npc, link, profile);
        applied.push(profile);
      } catch (error) {
        errors.push(`${profile}: ${error.message}`);
      }
    }

    if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
      ctx.clearRoute();
      void ctx.fetchMapState();
    }

    const destination = `${link.zone || `destination ${link.targetId}`} (${link.regionName || `region ${link.region}`})`;
    if (profiles.length === 1 && applied.length === 1) {
      setStatus(`Teleport request sent via ${npc.name} → ${destination}`, true);
      return;
    }
    if (applied.length) {
      const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
      const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
      setStatus(
        `Teleport via ${npc.name} sent on ${applied.length} profile${applied.length === 1 ? '' : 's'} → ${destination}${skippedText}${errorText}`,
        true
      );
      return;
    }
    setStatus(errors.join('; ') || 'Teleport request failed.', true);
  }

  async function stopMovement() {
    if (!state.selectedProfile) return;
    ctx.clearPendingNpcAction();
    const { profiles, skipped } = getMoveProfiles();
    if (!profiles.length) {
      setStatus('Start a worker before stopping movement.', true);
      return;
    }

    const applied = [];
    const errors = [];
    for (const profile of profiles) {
      try {
        await dataSource.requestStop(profile);
        applied.push(profile);
      } catch (error) {
        errors.push(`${profile}: ${error.message}`);
      }
    }

    if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
      ctx.clearRoute();
      void ctx.fetchMapState();
    }

    if (profiles.length === 1 && applied.length === 1) {
      setStatus('Stopped navlink movement.', true);
      return;
    }
    if (applied.length) {
      const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
      const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
      setStatus(
        `Stopped movement on ${applied.length} profile${applied.length === 1 ? '' : 's'}${skippedText}${errorText}`,
        true
      );
      return;
    }
    setStatus(errors.join('; ') || 'Stop movement failed.', true);
  }

  return {
    getMoveProfiles,
    moveDirect,
    moveWithNavlink,
    issueMove,
    moveToTargetWithRoute,
    setReverseScrollPoint,
    setTrainingArea,
    executeReturnPoint,
    setReturnPoint,
    executeTeleport,
    stopMovement
  };
}

function formatCoord(value) {
  return Math.round(value);
}

export function isReturnPointGate(entity) {
  if (!entity || Number(entity.uid) <= 0) return false;
  if (entity.category !== 'teleporter' && entity.category !== 'npc') return false;
  const name = String(entity.name || '').toLowerCase();
  const servername = String(entity.servername || '').toLowerCase();
  return name.includes('dimensional gate') || servername.includes('_gate');
}
