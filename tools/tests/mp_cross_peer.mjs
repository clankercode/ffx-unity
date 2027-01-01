// A multiplayer peer that is not FFXU: the browser client's own modules, loaded at run time from the folder that
// FFXU_TEST_WEB_MP_DIR names, and driven from outside (lane mp-crossimpl-test-rig). Those modules are AGPL. Nothing of
// them is in this repository, and nothing of them may be: this file only calls what they export, as a program of its own.
//
//   node mp_cross_peer.mjs smoke --relay ws://127.0.0.1:PORT/ffxmp
//        two web peers in one Wander room: Pose, map mark, chat, and a duel up to both Readies. Prints a line per step.
//   node mp_cross_peer.mjs host --relay URL [--name N] [--duel accept|challenge|off] [--mode 1-4] [--model N] [--for SECONDS]
//        makes a room, says `code=ABCD`, and stays in it: for an FFXU player to join.
//   node mp_cross_peer.mjs bot --server 127.0.0.1:PORT [ffxmp-bot's options]
//        stands in for ffxmp-bot in tools/mp-pair.sh: {"op":"join","code":"ABCD"} on stdin, JSON lines on stdout.
//        Like host, it walks as --model (2, Yuna), so that there is a figure to see: 0 is "just my color ring".
//        --duel both (tools/mp-pair.sh --bot --duel): takes a duel, and challenges the player to another one after it. The web
//        client's own check judges each Start ({"event":"start","problem":null}). There is no game here, so its characters act on
//        instinct at every turn the player's game tells the hash of, and after TURNS of them it gives its first duel up.
//        --battle coop|fiends: its Poses claim what the web client can do in a shared battle, and it plays its part of one: it
//        reads the Start, is ready, and gives a command for whoever is its own at each turn that the host counts. (It has no
//        game: so it has no hash of its own to say, attacks the first fiend whether that still stands or not, and leaves a
//        fiend's move to the fiend.)
//        (--duel and --battle are two runs: both play on the battle channel.)
//   node mp_cross_peer.mjs judge BOT.JSONL NAME
//        did the web client read everything that player sent the bot?
//   node mp_cross_peer.mjs codec < ASK.json > ANSWER.json
//        what the web codecs make of FFXU's payloads, and payloads of their own (MultiplayerCrossCodecTests).
//
// Only a relay on 127.0.0.1 is ever dialled. Exit: 0 passed, 1 failed, 2 wrong use.
import { readFileSync } from 'node:fs';
import { createInterface } from 'node:readline';
import { deflateRawSync, inflateRawSync } from 'node:zlib';
import { createHash, randomBytes } from 'node:crypto';
import { isAbsolute, join } from 'node:path';
import { pathToFileURL } from 'node:url';

const wrong = text => { process.stderr.write(`mp_cross_peer: ${text}\n`); process.exit(2); };
const wait = ms => new Promise(done => setTimeout(done, ms));
const hex = bytes => Buffer.from(bytes).toString('hex');
const unhex = text => new Uint8Array(Buffer.from(text, 'hex'));
const plain = value => JSON.stringify(value, (_, v) => typeof v === 'bigint' ? Number(v) : v instanceof Uint8Array ? hex(v) : v);

const WEB = process.env.FFXU_TEST_WEB_MP_DIR ?? '';
async function web(...names) {
  if (!WEB) wrong("set FFXU_TEST_WEB_MP_DIR to the web client's ffx-mp folder (the one with session.mjs)");
  if (!isAbsolute(WEB)) wrong('FFXU_TEST_WEB_MP_DIR is not an absolute path');
  const out = {};
  for (const name of names) {
    try { out[name] = await import(pathToFileURL(join(WEB, `${name}.mjs`)).href); }
    catch (e) { wrong(`the web client's ${name}.mjs does not load: ${e.message}`); }
  }
  return out;
}

// ---- options ----------------------------------------------------------------------------------------------------------

function options(args, known) {
  const got = {};
  for (let i = 0; i < args.length; i++) {
    const [, name, value] = /^--([a-z-]+)(?:=(.*))?$/s.exec(args[i]) ?? [];
    if (!name || !(name in known)) wrong(`no such option: ${args[i]}`);
    if (known[name] === true) got[name] = true; // a switch
    else if (value !== undefined) got[name] = value;
    else if (++i < args.length) got[name] = args[i];
    else wrong(`--${name} needs a value`);
  }
  return { ...known, ...got };
}

// The literal 127.0.0.1 and nothing else: a name could lead anywhere.
function loopback(url) {
  const [, port] = /^ws:\/\/127\.0\.0\.1:([1-9][0-9]{0,4})\/ffxmp$/.exec(url ?? '') ?? [];
  if (!port || Number(port) > 65535) wrong(`a relay on this machine only (ws://127.0.0.1:PORT/ffxmp), not ${url}`);
  return url;
}

// ---- a peer -----------------------------------------------------------------------------------------------------------

const EVERYONE = 0xffffffff, STICKY = 1;
const CHANNEL = { pose: 1, battle: 3, fiends: 4, mark: 6, scene: 7, duel: 9 };
const MODES = { coop: 1, fiends: 2, hunt: 3, wander: 4 };

// One web client's session, and what a page would do around it: answers the relay's host probes, keeps the members, and
// plays the duel flow. `heard` gets each message the session gives out.
class Peer {
  constructor(lib, { name, color, answer = 'decline', duel = 'off', heard = () => {} }) {
    Object.assign(this, { lib, name, color, answer, duel, messages: [], closed: null, room: null });
    this.T = lib.codec.TYPE;
    this.session = new lib.session.MpSession({ transport: lib.transport.webSocketTransport(), onEvent: event => {
      if (event.kind === 'closed' || event.kind === 'refused') this.closed ??= event.reason;
      if (event.kind !== 'message') return;
      this.messages.push(event.message);
      this.on(event.message);
      heard(event.message);
    } });
    this.duels = lib['pvp-channel'].createPvpChannel({
      me: () => this.room?.you ?? 0, inRoom: () => this.room != null, now: () => performance.now(),
      relay: lib['pvp-channel'].relayTo(this.session), mode: () => this.room?.mode ?? 0, host: () => this.room?.host ?? 0,
      member: id => this.session.members.get(id) ?? null,
      buildRecords: (picks, bracket) => this.records(picks, bracket),
      faulted: e => { this.fault ??= e; },
    });
  }

  on(m) {
    const { T, session } = this;
    if (m.type === T.Welcome) this.welcome = m;
    else if (m.type === T.RoomJoined) this.room = { code: m.code, mode: m.mode, host: m.host, you: m.you };
    else if (m.type === T.RoomLeft) this.room = null;
    else if (m.type === T.HostChanged && this.room) this.room.host = m.host;
    else if (m.type === T.HostSettled && this.room && m.scope === 0) this.room.host = m.host;
    else if (m.type === T.HostProbe) session.send({ type: T.HostAlive, scope: 0, nonce: m.nonce });
    else if (m.type === T.HostOffer && this.answer !== 'silent') {
      const answer = { decline: 0, accept: 1, not_yet: 2 }[this.answer], why = answer === 0 ? 3 : answer === 2 ? 2 : 0;
      session.send({ type: T.HostAnswer, scope: 0, epoch: m.epoch, offer: m.offer, answer, why, ctx: answer === 1 ? m.ctx : new Uint8Array() });
    } else if (m.type === T.ReplayDone) this.settled = true;
    else if (m.type === T.Relayed && m.channel === CHANNEL.duel) this.duels.onRelayed(m, !this.settled);
    else if (m.type === T.Relayed && m.channel === CHANNEL.battle && this.duel === 'both' && this.settled) {
      this.reading = (this.reading ?? Promise.resolve()).then(() => this.onBattle(m)).catch(e => { this.fault ??= e; });
    } else if (m.type === T.Relayed && m.channel === CHANNEL.pose) (this.caps ??= new Map()).set(m.from, this.lib['pose-caps'].readPoseCaps(m.payload)?.caps ?? 0);
  }

  connect(url) {
    const { chat: { CHAT }, handover: { HANDOVER } } = this.lib;
    this.session.connect(url, { name: this.name, color: this.color, version: 'ffxu-test', features: CHAT.features.CHAT | HANDOVER, once: true });
  }

  send(message) {
    if (!this.session.send(message)) throw new Error(`${this.name}: the web session did not take a message of type ${message.type}`);
  }
  relay(channel, payload, flags = 0, target = 0) { this.send({ type: this.T.Relay, channel, target, flags, payload }); }

  // The first message from `from` on that fits; an Error of the relay's ends the wait with its text.
  async next(type, fits = () => true, from = 0, seconds = 8) {
    const what = Object.keys(this.T).find(key => this.T[key] === type), end = performance.now() + seconds * 1000;
    for (;;) {
      const news = this.messages.slice(from), hit = news.find(m => m.type === type && fits(m));
      if (hit) return hit;
      const no = news.find(m => m.type === this.T.Error);
      if (no) throw new Error(`${this.name}: the relay says ${no.message} (${no.code})`);
      if (this.closed) throw new Error(`${this.name}: the session closed (${this.closed})`);
      if (performance.now() > end) throw new Error(`${this.name}: no ${what} in ${seconds} s`);
      await wait(10);
    }
  }
  mark() { return this.messages.length; }

  // What the page does each frame for a duel: the clock, a yes to a challenge, the picks, and Ready.
  playDuel() {
    const { PHASE } = this.lib['pvp-flow'], flow = this.duels.flow;
    this.duels.tick();
    if (this.duel === 'off') return flow.phase;
    if (flow.phase === PHASE.Incoming) this.duels.send(flow.accept());
    if (flow.phase === PHASE.Draft && flow.draft.turn === flow.myTeam) this.duels.send(flow.pick(flow.draft.autoPick(0x7f, [0, 1, 2])));
    // (a Ready may be asked for again until the relay brings it back: once is enough)
    if (flow.phase === PHASE.Preview && this.said !== flow.id) { this.said = flow.id; this.duels.send(flow.ready()); }
    return flow.phase;
  }

  // The team this peer shows. In a live game it has to load: so it is the player's own records under our characters' names, or,
  // once a Start has brought a whole save, what the web client makes of that one.
  records(picks, bracket) {
    const { 'pvp-wire': W, 'pvp-records': R } = this.lib, { flow } = this.duels;
    if (this.duel !== 'both') return { state: 'ready', team: sampleTeam(W, picks) };
    if (this.save) return { state: 'ready', team: R.team(this.save, picks, bracket, () => ({ hp: 0, mp: 0, stats: new Uint8Array(8) }), () => null) };
    const theirs = flow.myTeam === W.TEAM.A ? flow.recordsB : flow.recordsA;
    return theirs ? { state: 'ready', team: twins(W, theirs, picks) } : { state: 'wait' };
  }

  // The battle of a duel, as far as it can be played without a game.
  async onBattle(m) {
    const { coop: C, 'pvp-flow': F } = this.lib, { flow } = this.duels, kind = m.payload[0];
    if (kind === C.KIND.Start) {
      const s = await this.judge(m.payload, 'theirs', start => flow.admitsStart(start.opponent?.duelId ?? 0, m.from) ? null : 'this game has not agreed to it');
      if (!s) return;
      this.save ??= s.save;
      this.fight = { id: s.battleId, them: m.from, mine: [...flow.draft.picksB], gives: true };
      flow.toFight();
      return this.battle(C.encodeSmall(C.KIND.Ready, s.battleId));
    }
    const { fight } = this, small = fight && C.decodeSmall(m.payload);
    if (!small || small.battleId !== fight.id) return;
    if (kind === C.KIND.Go) fight.go = true;
    else if (kind === C.KIND.Ready && fight.ours && !fight.said) { fight.said = true; this.battle(C.encodeSmall(C.KIND.Go, fight.id), EVERYONE); }
    else if (kind === C.KIND.Dropped) this.over(small.a === F.DROP.DuelSilent ? 'silent' : 'dropped');
    else if (kind === C.KIND.Hash && fight.go) {
      if (fight.gives && small.a > TURNS) { this.battle(C.encodeSmall(C.KIND.Dropped, fight.id, 1, 0), EVERYONE); return this.over('given up'); }
      for (const actor of fight.mine) {
        const block = new Uint8Array(0x48);
        block[0] = actor;
        this.battle(C.encodeCmd({ battleId: fight.id, turn: small.a, actor, block, gil: 0 }));
      }
    }
  }
  battle(payload, target = 0) { this.relay(CHANNEL.battle, payload, 0, target); }
  over(how) {
    const { flow } = this.duels, now = performance.now();
    print({ event: 'over', battle: this.fight.id, how });
    this.fight = null;
    this.fought = (this.fought ?? 0) + 1;
    this.after = now;
    flow.finish(this.lib['pvp-sync'].RESULT.BForfeits, now);
    flow.dismiss();
  }
  // Is a Start the duel that both agreed on? The web client says so, and a line tells what it said. The Start, or null.
  async judge(payload, whose, first = () => null) {
    const { coop: C, 'pvp-flow': F } = this.lib, agreed = F.PvpStart.agreedOf(this.duels.flow);
    const s = await C.decodeStart(payload, (packed, size) => new Uint8Array(inflateRawSync(packed, { maxOutputLength: size })));
    const problem = !s.ok ? s.error : first(s) ?? F.PvpStart.startProblem({ ...s, saveBlock: s.save }, s.a, s.b, agreed);
    print({ event: 'start', whose, battle: s.battleId, rules: s.rules, bytes: payload.length, problem: problem ?? null });
    return problem ? null : s;
  }
  // Each frame: the second duel's challenge, and its Start when the countdown is over.
  async playBattle() {
    const { coop: C, 'pvp-flow': F, 'pvp-wire': W } = this.lib, { flow } = this.duels, now = performance.now();
    if (this.duel !== 'both' || !this.fought || this.making) return;
    const them = this.caps && [...this.caps].find(([id, caps]) => id !== this.room.you && F.supportsDuels(caps))?.[0];
    if (this.fought === 1 && them && now - this.after > 20_000 && (flow.phase === F.PHASE.Idle || flow.phase === F.PHASE.Closed)) {
      this.after = now - 10_000; // (the player's game may still be busy: then again in ten seconds)
      flow.dismiss();
      this.challenge(them);
    }
    if (!flow.startDue(now) || this.fight) return;
    this.making = true;
    const { picksA, picksB } = flow.draft, me = this.room.you, id = ((me & 0xffff) << 16 | 2) >>> 0;
    const body = C.encodeStart({ battleId: id, label: F.STAGE_LABEL, flags: F.START_FLAGS_DUEL, seed: new Uint8Array(randomBytes(C.SEED_SIZE)),
      save: F.PvpStart.startBlock(this.save, flow.recordsA), seats: F.PvpStart.seats(picksA, me, picksB, flow.accepter),
      rules: F.PvpStart.rules(OUR_CAPS(C), this.caps.get(flow.accepter)), a: F.ENCOUNTER_A, b: F.ENCOUNTER_B,
      opponent: W.blockToBytes(F.PvpStart.block(flow.bracket, picksA, flow.recordsB, flow.id, flow.recordsA)) }, raw => new Uint8Array(deflateRawSync(raw)));
    if (await this.judge(body, 'ours')) {
      this.fight = { id, them: flow.accepter, mine: [...picksA], ours: true };
      this.battle(body);
      flow.toFight();
    }
    this.making = false;
  }
  challenge(id) {
    const { flow } = this.duels;
    if (!flow.compose(id)) throw new Error(`${this.name}: the web client composes no challenge now`);
    this.duels.send(flow.send(performance.now()));
  }
}

// Of its first duel the peer plays so many turns. And what its Pose claims when it duels.
const TURNS = 6, OUR_CAPS = C => C.POSE_CAP.Pvp | C.POSE_CAP.ParityRules | C.POSE_CAP.ParityRules2;

// Another player's team under other characters' names: what a game could load of it, it can load of this one.
function twins(W, theirs, characters) {
  const { SAVE, REC } = W, names = ['Tidus', 'Yuna', 'Auron', 'Kimahri', 'Wakka', 'Lulu', 'Rikku'];
  const records = characters.map((chr, i) => {
    const r = theirs.records[i % theirs.records.length], own = (gear, weapon) => {
      const g = Uint8Array.from(gear);
      g[SAVE.GEAR_OWNER] = chr;
      if (weapon) { g[SAVE.GEAR_MODEL] = W.weaponModelRange(chr).min; g[SAVE.GEAR_MODEL + 1] = SAVE.WEAPON_MODEL_HI; }
      return g;
    };
    const name = new Uint8Array(REC.NAME);
    [...names[chr]].forEach((c, at) => { name[at] = c < 'a' ? c.charCodeAt(0) - 65 + 0x50 : c.charCodeAt(0) - 97 + 0x70; });
    const weapon = own(r.weapon, true), armour = r.ownedArmour.length ? own(r.armour) : r.armour;
    return { ...r, chr, name, weapon, armour, ownedWeapons: [weapon], ownedArmour: r.ownedArmour.length ? [armour] : [] };
  });
  return { ...theirs, records };
}

// Three characters nobody's save has: every byte is made here, and the web client's own check finds them fit to fight.
function sampleTeam(W, characters) {
  const { SAVE, REC } = W;
  const count = (n, from) => Uint8Array.from({ length: n }, (_, i) => (from + 3 * i) & 0xff);
  const piece = (chr, kind, nth) => {
    const gear = count(REC.GEAR, 40 * kind + 7 * nth + chr);
    gear[SAVE.GEAR_IN_USE] = 1;
    gear[SAVE.GEAR_FLAGS] = 0;
    gear[SAVE.GEAR_OWNER] = chr;
    gear[SAVE.GEAR_KIND] = kind;
    if (kind === SAVE.KIND_WEAPON) { gear[SAVE.GEAR_MODEL] = W.weaponModelRange(chr).min + nth; gear[SAVE.GEAR_MODEL + 1] = SAVE.WEAPON_MODEL_HI; }
    return gear;
  };
  const records = characters.map(chr => {
    const plySave = count(REC.PLY_SAVE, 16 * chr);
    plySave[SAVE.PS_WEAPON] = 2 * chr;
    plySave[SAVE.PS_ARMOUR] = 2 * chr + 1;
    const ownedWeapons = [0, 1].map(n => piece(chr, SAVE.KIND_WEAPON, n)), ownedArmour = [piece(chr, SAVE.KIND_ARMOUR, 0)];
    return { chr, plySave, weapon: ownedWeapons[0], armour: ownedArmour[0], ownedWeapons, ownedArmour, abiMap: count(REC.ABI_MAP, chr),
      name: count(REC.NAME, 0x50), sums: { hp: 1000 + chr, mp: 100 + chr, stats: count(REC.STAT_BYTES, 20) } };
  });
  const bag = W.emptyBag();
  for (let i = 0; i < 5; i++) { bag.ids[i] = 0x2000 + i; bag.counts[i] = 1 + i; }
  return { records, sharedCommands: count(W.SHARED_COMMANDS, 1), bag };
}

const PEER_MODULES = ['codec', 'session', 'transport', 'chat', 'handover', 'wander', 'pose-caps', 'mapmark', 'fiend-wire', 'scene-mirror',
  'coop', 'coop-cmd', 'pvp-wire', 'pvp-flow', 'pvp-channel', 'pvp-sync', 'pvp-records'];

// Its part of the battles that the room's host shares, by the web client's own messages and its own rules of who may command
// whom. Everything it hears is counted, and said in one line at the End.
class Fighter {
  constructor(peer, lib) { Object.assign(this, { peer, lib, battle: null }); }

  tell(payload) { this.peer.relay(CHANNEL.battle, payload); }

  async heard({ from, payload }) {
    const { coop: C, 'coop-cmd': rules } = this.lib, { room } = this.peer, host = from === room?.host;
    if (host && payload[0] === C.KIND.Start && payload.length > C.SIZES.reel) {
      const s = await C.decodeStart(payload, (packed, size) => new Uint8Array(inflateRawSync(packed, { maxOutputLength: size })));
      if (!s.ok) return print({ event: 'refused', why: s.reason ?? s.error ?? 'the web client does not read the Start' });
      const mine = s.seats.flatMap((id, slot) => id === room.you ? [slot] : []);
      this.battle = { id: s.battleId, mine, ledger: rules.cmdBattle({ battleId: s.battleId, seats: [...s.seats], flags: s.flags }),
        hashes: 0, commands: 0, untaken: 0, seats: 0, dropped: 0 };
      print({ event: 'start', battle: s.battleId, label: s.label, rules: s.rules, flags: s.flags, mine });
      return this.tell(C.encodeSmall(C.KIND.Ready, s.battleId, 0, 0));
    }
    const b = this.battle;
    if (!b) return;
    if (payload.length === C.SIZES.cmd) {
      const c = C.decodeCmd(payload);
      b.commands++;
      if (!c || b.ledger.receive(c, from, room.host) !== 'queued') b.untaken++;
      return;
    }
    const m = payload.length === C.SIZES.small ? C.decodeSmall(payload) : null;
    if (m?.battleId !== b.id) return;
    if (m.kind === C.KIND.Dropped) b.dropped++;
    if (!host) return;
    if (m.kind === C.KIND.Go) { b.go = true; print({ event: 'go', battle: b.id }); }
    if (m.kind === C.KIND.Seat) b.seats++;
    if (m.kind === C.KIND.Hash && b.go) {
      b.hashes++;
      for (const actor of b.mine) if (actor <= 6 || actor >= 0x14) this.tell(C.encodeCmd({ battleId: b.id, turn: m.a, actor, block: this.move(actor), gil: 0 }));
    }
    if (m.kind === C.KIND.End) {
      const { id, hashes, commands, untaken, seats, dropped } = b;
      print({ event: 'end', battle: id, result: m.a, hash: m.b, hashes, commands, untaken, seats, dropped });
      this.battle = null;
    }
  }

  // The block of a menu's Attack at the first fiend's slot; for a fiend the one that leaves the choice to it.
  move(actor) {
    const block = new Uint8Array(0x48);
    block[0] = actor;
    if (actor > 6) return block;
    block[3] = 1;
    for (const at of [8, 0x18, 0x28]) { block[at] = 0xff; block[at + 2] = 0xff; }
    block.set([0x00, 0x30], 8);
    block[0x12] = 0x10;
    return block;
  }
}

// A Pose as a page in a Wander room writes it; p.fiends: as one that can play Fiend Master.
function pose(lib, p) {
  const { pageCaps2, CAPS2 } = lib['pose-caps'], caps2 = pageCaps2(null) | (p.fiends ? CAPS2.FiendMaster : 0);
  return lib.wander.encodePose({ tick: 0, facing: 0, speed: 0, anim: 0, state: 0, ...p }, { model: p.model ?? 0, gait: p.gait ?? -1,
    capabilities: p.caps ?? 0, capabilities2: caps2 });
}

// What the web client's own readers make of a relay, for the channels it reads; `read` is false for one it drops.
function readRelay(lib, m) {
  const got = (() => {
    switch (m.channel) {
      case CHANNEL.pose: return lib.wander.decodePose(m.payload);
      case CHANNEL.mark: return lib.mapmark.readMark(m.payload);
      case CHANNEL.scene: return lib['scene-mirror'].readFrame(m.payload);
      case CHANNEL.duel: return lib['pvp-wire'].tryReadDuel(m.payload);
      case CHANNEL.fiends: try {
        const { KIND, readTargetedSet, readZone, readCarry, acceptSpawn } = lib['fiend-wire'], kind = m.payload[0];
        if (kind === KIND.Zone) return readZone(m.payload);
        if (kind === KIND.Carry) return { formation: readCarry(m.payload) };
        if (kind === KIND.Spawn) { const id = acceptSpawn(m.from, m.from, false, m.payload); return id == null ? null : { id }; }
        return readTargetedSet(m.payload);
      } catch { return null; }
      case CHANNEL.battle: {
        const { SIZES, decodeSmall, decodeCmd, decodeLimit, decodeReel } = lib.coop;
        const reader = { [SIZES.small]: decodeSmall, [SIZES.cmd]: decodeCmd, [SIZES.limit]: decodeLimit, [SIZES.reel]: decodeReel }[m.payload.length];
        return reader?.(m.payload); // (a Start is read where it is played: Fighter)
      }
      default: return undefined; // the web client does not read it
    }
  })();
  return got === undefined ? {} : { read: got !== null };
}

// ---- smoke ------------------------------------------------------------------------------------------------------------

async function smoke(args) {
  const url = loopback(options(args, { relay: '' }).relay), lib = await web(...PEER_MODULES);
  const { TYPE: T } = lib.codec, { CHAT } = lib.chat;
  const a = new Peer(lib, { name: 'WebA', color: 0x4fc3f7ff, duel: 'challenge' }), b = new Peer(lib, { name: 'WebB', color: 0xffb74dff, duel: 'accept' });
  let step = 'start';
  const ok = detail => console.log(`ok: ${step}${detail ? ` (${detail})` : ''}`);
  const same = (got, want, what) => {
    for (const key of Object.keys(want)) {
      const near = typeof want[key] === 'number' ? Math.abs(got?.[key] - want[key]) < 1e-2 : got?.[key] === want[key];
      if (!near) throw new Error(`${what}.${key} is ${got?.[key]}, not ${want[key]}`);
    }
  };
  const relayed = (peer, from, channel, at) => peer.next(T.Relayed, m => m.channel === channel && m.from === from.room.you, at);
  try {
    step = 'both web peers connect with protocol 2';
    for (const peer of [a, b]) {
      peer.connect(url);
      const { proto, features } = await peer.next(T.Welcome);
      same({ proto, chat: features & CHAT.features.CHAT, handover: features & lib.handover.HANDOVER },
        { proto: 2, chat: CHAT.features.CHAT, handover: lib.handover.HANDOVER }, 'Welcome');
    }
    ok(`players ${a.welcome.player_id} and ${b.welcome.player_id}`);

    step = 'WebA makes a Wander room, and WebB finds it in the list';
    a.send({ type: T.CreateRoom, name: 'cross smoke', password: '', mode: MODES.wander, max_players: 4, settings: new Uint8Array() });
    const { code } = await a.next(T.RoomJoined);
    await a.next(T.ReplayDone);
    b.send({ type: T.ListRooms });
    const listed = (await b.next(T.RoomList)).rooms.find(room => room.code === code);
    same(listed, { name: 'cross smoke', mode: MODES.wander, players: 1, max_players: 4 }, 'room');
    ok(`code ${code}`);

    step = "a Pose sent before WebB joins is replayed to it";
    const first = { tick: 7, room: 133, x: 12.5, y: -3.25, z: 800, facing: 0.5, speed: 110, state: 4, model: 0x20f8, gait: 60 };
    a.relay(CHANNEL.pose, pose(lib, first), STICKY);
    let at = a.mark();
    b.send({ type: T.JoinRoom, code, password: '', spectator: 0 });
    await b.next(T.ReplayDone);
    same(await a.next(T.MemberJoined, () => true, at), { id: b.room.you, name: 'WebB' }, 'member');
    same(lib.wander.decodePose((await relayed(b, a, CHANNEL.pose, 0)).payload), first, 'Pose');
    ok();

    step = 'Poses go both ways, whole and in order';
    for (const [from, to] of [[a, b], [b, a]]) {
      at = to.mark();
      const sent = Array.from({ length: 5 }, (_, i) => ({ tick: 100 + i, room: 133, x: i * 10, y: 0, z: -i, facing: i / 4, speed: i * 20 }));
      for (const p of sent) from.relay(CHANNEL.pose, pose(lib, p), STICKY);
      await to.next(T.Relayed, m => m.channel === CHANNEL.pose && lib.wander.decodePose(m.payload)?.tick === 104, at);
      const got = to.messages.slice(at).filter(m => m.type === T.Relayed && m.channel === CHANNEL.pose);
      if (got.length !== 5) throw new Error(`${got.length} Poses, not 5`);
      got.forEach((m, i) => same(lib.wander.decodePose(m.payload), sent[i], `Pose ${i}`));
      same(lib['pose-caps'].readPoseCaps(got[0].payload), { caps: 0, caps2: lib['pose-caps'].pageCaps2(null) }, 'caps');
    }
    ok('5 each way');

    step = 'map marks go both ways';
    const marks = [{ op: 0, style: 1, ttl_s: 8, seq: 1, room: 133, x: 10.5, y: 0, z: -20.25, snap_kind: 0, snap_id: 0 },
      { op: 1, style: 0, ttl_s: 0, seq: 2, room: 133, x: -99, y: 5, z: 42, snap_kind: 2, snap_id: 513 }];
    for (const [from, to, mark] of [[a, b, marks[0]], [b, a, marks[1]]]) {
      at = to.mark();
      from.relay(CHANNEL.mark, lib.mapmark.writeMark(mark), mark.op === 0 ? 0 : STICKY);
      same(lib.mapmark.readMark((await relayed(to, from, CHANNEL.mark, at)).payload), mark, 'mark');
    }
    ok('a ping and a waypoint');

    step = 'chat goes both ways in the room';
    for (const [from, to, text] of [[a, b, 'hello from A'], [b, a, 'and back: \u00e9 \u3042']]) {
      at = to.mark();
      from.send({ type: T.Say, scope: CHAT.scope.ROOM, to: 0, cid: 1, flags: 0, text });
      same(await to.next(T.Said, () => true, at), { scope: CHAT.scope.ROOM, from: from.room.you, text }, 'Said');
    }
    ok();

    step = 'a duel goes from the challenge to both Readies';
    const { PHASE } = lib['pvp-flow'], { teamToBytes, KIND } = lib['pvp-wire'], end = performance.now() + 15_000;
    at = b.mark();
    a.challenge(b.room.you);
    for (let one = '', two = ''; one !== PHASE.Armed || two !== PHASE.Armed;) {
      [one, two] = [a.playDuel(), b.playDuel()];
      for (const peer of [a, b]) {
        if (peer.fault) throw peer.fault;
        if (peer.duels.flow.phase === PHASE.Closed) throw new Error(`${peer.name} closed it: ${peer.duels.flow.note?.key}`);
      }
      if (performance.now() > end) throw new Error(`WebA is at ${one}, WebB at ${two}`);
      await wait(10);
    }
    const [fa, fb] = [a.duels.flow, b.duels.flow];
    if (fa.id !== fb.id || fa.id === 0) throw new Error(`two duels: ${fa.id} and ${fb.id}`);
    for (const side of ['picksA', 'picksB']) if (`${fa.draft[side]}` !== `${fb.draft[side]}`) throw new Error(`${side}: ${fa.draft[side]} and ${fb.draft[side]}`);
    for (const side of ['recordsA', 'recordsB']) if (hex(teamToBytes(fa[side])) !== hex(teamToBytes(fb[side]))) throw new Error(`${side} are not the same`);
    const kinds = b.messages.slice(at).filter(m => m.type === T.Relayed && m.channel === CHANNEL.duel).map(m => m.payload[0]);
    const wanted = [KIND.Challenge, KIND.Accept, ...Array(6).fill(KIND.Pick), KIND.Records, KIND.Records, KIND.Ready, KIND.Ready];
    if (`${kinds}` !== `${wanted}`) throw new Error(`the messages were of kinds ${kinds}`);
    ok(`A has ${fa.draft.picksA}, B has ${fa.draft.picksB}, ${kinds.length} messages`);

    step = 'WebB leaves, and WebA hears of it';
    at = a.mark();
    const gone = b.room.you;
    b.send({ type: T.LeaveRoom });
    same(await a.next(T.MemberLeft, () => true, at), { id: gone, reason: 0 }, 'MemberLeft');
    ok();
    console.log('PASS');
  } catch (e) {
    console.log(`FAIL: ${step}: ${e.message}`);
    process.exitCode = 1;
  } finally { for (const peer of [a, b]) peer.session.close(); }
}

// ---- in a room with an FFXU player ------------------------------------------------------------------------------------

// Walks a circle round `center` at 15 Hz, pings where it stands every ten seconds, and plays its part of a duel.
function walk(peer, lib, { center, radius, lap, room, model }) {
  let tick = 0, seq = 0;
  const begun = performance.now(), [cx, cy, cz] = center;
  return setInterval(() => {
    if (!peer.room || !peer.settled) return;
    const turn = 2 * Math.PI * ((performance.now() - begun) / 1000 % lap) / lap, x = cx + radius * Math.cos(turn), z = cz + radius * Math.sin(turn);
    const facing = Math.atan2(Math.cos(turn), -Math.sin(turn)), speed = 2 * Math.PI * radius / lap;
    const { ParityRules, ParityRules2 } = lib.coop.POSE_CAP;
    const caps = peer.duel !== 'off' ? OUR_CAPS(lib.coop) : peer.fighter ? ParityRules | ParityRules2 : 0;
    peer.session.send({ type: peer.T.Relay, channel: CHANNEL.pose, target: 0, flags: STICKY,
      payload: pose(lib, { tick: tick++, room, x, y: cy, z, facing, speed, gait: speed, caps, model, fiends: peer.fighter?.fiends }) });
    if (tick % 150 === 1) peer.session.send({ type: peer.T.Relay, channel: CHANNEL.mark, target: 0, flags: 0,
      payload: lib.mapmark.writeMark({ op: 0, style: 0, ttl_s: 8, seq: ++seq & 0xffff, room, x, y: cy, z, snap_kind: 0, snap_id: 0 }) });
    peer.playDuel();
    peer.playBattle().catch(e => { peer.fault ??= e; });
  }, 1000 / 15);
}

function place(o) {
  const center = String(o.center).split(',').map(Number), number = key => {
    const n = Number(o[key]);
    if (!Number.isFinite(n) || n < 0) wrong(`--${key} is no number: ${o[key]}`);
    return n;
  };
  if (center.length !== 3 || !center.every(Number.isFinite)) wrong(`--center is x,y,z, not ${o.center}`);
  const model = number('model');
  if (!Number.isInteger(model) || model > 0xffff) wrong(`--model is a number a Pose can carry, not ${o.model}`);
  return { center, radius: number('radius'), lap: number('lap') || 1, room: number('room'), model };
}

const ANSWERS = ['accept', 'decline', 'not_yet', 'silent'];
const print = line => process.stdout.write(`${plain(line)}\n`);

// The lines ffxmp-bot prints, so far as tools/mp-pair.sh reads them, and with each relay whether the web client reads it.
function report(lib, hide) {
  const names = Object.fromEntries(Object.entries(lib.codec.TYPE).map(([name, type]) => [type, name]));
  return m => {
    const { type, payload, settings, ...rest } = m, name = names[type];
    if (hide.has(name)) return;
    print({ type: name, ...rest, ...(settings && { settings_hex: hex(settings) }), ...(payload && { payload_hex: hex(payload), ...readRelay(lib, m) }) });
  };
}

// Runs on until a signal, `seconds` (0: for ever), a fault of its own or the end of the session: the last two are failures.
function untilStopped(peer, timer, seconds) {
  let over = false;
  const stop = why => {
    if (over) return;
    over = true;
    if (why) { process.stderr.write(`mp_cross_peer: ${why}\n`); process.exitCode = 1; }
    clearInterval(timer);
    peer.session.close();
    setTimeout(() => process.exit(), 100); // (its Bye goes out first)
  };
  for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.on(signal, () => stop());
  if (seconds > 0) setTimeout(() => stop(), seconds * 1000);
  setInterval(() => {
    if (peer.fault) stop(peer.fault.stack);
    else if (peer.closed) stop(`the session closed: ${peer.closed}`);
  }, 100);
}

async function bot(args) {
  const o = options(args, { server: '', name: 'WebBot', color: '0x4cc3f7ff', 'presence-sim': true, room: '0', center: '0,0,0', radius: '150',
    lap: '12', model: '2', linger: '', hide: '', features: '', 'handover-answer': 'silent', duel: 'off', battle: 'off' });
  if (!['off', 'coop', 'fiends'].includes(o.battle)) wrong('--battle is coop, fiends or off');
  if (!ANSWERS.includes(o['handover-answer'])) wrong(`--handover-answer is one of ${ANSWERS.join(', ')}`);
  if (!['accept', 'off', 'both'].includes(o.duel)) wrong('--duel is accept, both or off');
  if (o.duel !== 'off' && o.battle !== 'off') wrong('--duel and --battle are two runs');
  const url = loopback(`ws://${o.server}/ffxmp`), where = place(o), lib = await web(...PEER_MODULES);
  const said = report(lib, new Set(o.hide.split(',').map(name => name.trim())));
  let row = Promise.resolve(); // (a Start takes a moment to read, and what follows it waits)
  const peer = new Peer(lib, { name: o.name, color: Number(o.color) >>> 0, answer: o['handover-answer'], duel: o.duel,
    heard: m => {
      said(m);
      if (m.type === lib.codec.TYPE.Relayed && m.channel === CHANNEL.battle) row = row.then(() => peer.fighter?.heard(m)).catch(e => { peer.fault ??= e; });
    } });
  if (o.battle !== 'off') peer.fighter = Object.assign(new Fighter(peer, lib), { fiends: o.battle === 'fiends' });
  peer.connect(url);
  untilStopped(peer, walk(peer, lib, where), 0);
  for await (const line of createInterface({ input: process.stdin })) {
    if (!line.trim()) continue;
    const command = JSON.parse(line);
    if (command.op !== 'join') wrong(`only {"op":"join"} is known here, not ${line}`);
    await peer.next(peer.T.Welcome);
    peer.send({ type: peer.T.JoinRoom, code: command.code, password: command.password ?? '', spectator: 0 });
  } // (the end of stdin is not the end of the run: tools/mp-pair.sh asks for --linger never)
}

async function host(args) {
  const o = options(args, { relay: '', name: 'WebHost', color: '0xffb74dff', room: '0', center: '0,0,0', radius: '25', lap: '10',
    model: '2', mode: '4', duel: 'accept', for: '0' });
  if (!['accept', 'challenge', 'off'].includes(o.duel)) wrong('--duel is accept, challenge or off');
  if (!/^[1-4]$/.test(o.mode)) wrong('--mode is 1 Co-op, 2 Fiend Master, 3 Hunt or 4 Wander');
  const url = loopback(o.relay), where = place(o), lib = await web(...PEER_MODULES);
  const said = report(lib, new Set(['Pong', 'PingTable', 'LinkTable', 'AckServer', 'HostProbe']));
  const peer = new Peer(lib, { name: o.name, color: Number(o.color) >>> 0, answer: 'accept', duel: o.duel, heard: m => {
    // it stands where the first player to come stands
    if (m.type === lib.codec.TYPE.Relayed && m.channel === CHANNEL.pose && !where.found) {
      const p = lib.wander.decodePose(m.payload);
      if (p) Object.assign(where, { found: true, room: p.room, center: [p.x, p.y, p.z] });
    }
    said(m);
  } });
  peer.connect(url);
  await peer.next(peer.T.Welcome);
  peer.send({ type: peer.T.CreateRoom, name: 'cross peer', password: '', mode: Number(o.mode), max_players: 4, settings: new Uint8Array() });
  const { code } = await peer.next(peer.T.RoomJoined);
  process.stdout.write(`code=${code}\n`);
  let phase = '';
  setInterval(() => {
    const flow = peer.duels.flow, other = [...peer.session.members.keys()].find(id => id !== peer.room?.you);
    if (o.duel === 'challenge' && other && !peer.challenged && peer.messages.some(m => m.type === peer.T.Relayed && m.from === other)) {
      peer.challenged = true;
      peer.challenge(other);
    }
    if (flow.phase !== phase) print({ event: 'duel', phase: phase = flow.phase, note: flow.note?.key });
  }, 100);
  untilStopped(peer, walk(peer, lib, where), Number(o.for));
}

// ---- judge ------------------------------------------------------------------------------------------------------------

function judge([file, name]) {
  if (!file || !name) wrong('judge BOT.JSONL NAME');
  const ids = new Set(), counts = new Map();
  for (const text of readFileSync(file, 'utf8').split('\n')) {
    let m;
    try { m = JSON.parse(text); } catch { continue; } // (the line being written when it was stopped)
    for (const member of m.type === 'RoomJoined' ? m.members : m.type === 'MemberJoined' ? [m] : []) if (member.name === name) ids.add(member.id);
    if (m.type !== 'Relayed' || !ids.has(m.from)) continue;
    const c = counts.get(m.channel) ?? { read: 0, dropped: 0, unread: 0, first: '' };
    c[m.read === undefined ? 'unread' : m.read ? 'read' : 'dropped']++;
    if (m.read === false) c.first ||= m.payload_hex.slice(0, 120);
    counts.set(m.channel, c);
  }
  let bad = (counts.get(CHANNEL.pose)?.read ?? 0) < 3;
  for (const [channel, c] of [...counts].sort(([x], [y]) => x - y)) {
    console.log(`channel ${channel}: the web client read ${c.read}, dropped ${c.dropped}, has no reader for ${c.unread}${c.first && ` (first dropped: ${c.first})`}`);
    bad ||= c.dropped > 0;
  }
  console.log(bad ? `FAIL: the web client did not read all that ${name} sent` : `PASS: the web client read all that ${name} sent`);
  process.exitCode = bad ? 1 : 0;
}

// ---- codec ------------------------------------------------------------------------------------------------------------

// Each kind of payload as `fields`, by the names FFXU's Lua gives them, so that one table can be compared with the other:
//   read(bytes)   what the web client reads, or null when it drops the payload
//   write(fields) the payload the web client writes for them, or null for what it cannot send
//   samples       fields it writes payloads for, which FFXU then has to read
function codecs(lib) {
  const { coop: C, 'pvp-wire': W, 'fiend-wire': F, 'scene-mirror': S } = lib, limit = lib['coop-limit'], deflate = { deflateRaw: raw => new Uint8Array(deflateRawSync(raw)) };
  const SMALL = { ready: [C.KIND.Ready], go: [C.KIND.Go], hash: [C.KIND.Hash, 'turn', 'hash'], end: [C.KIND.End, 'result', 'hash'],
    dropped: [C.KIND.Dropped, 'reason', 'detail'], seat: [C.KIND.Seat, 'from', 'to'] };
  const QUARTER = Math.PI / 2, set = bits => (bits ? 1 : 0);
  const row = f => ({ id: f.id, label: f.label, x: f.pos.x, y: f.pos.y, z: f.pos.z, facing: F.fromGameFacing(f.facing), mood: f.mood, hunter: f.hunter, hidden: f.hidden });
  const fiend = f => ({ ...f, pos: { x: f.x, y: f.y, z: f.z }, facing: QUARTER - f.facing });
  const { Hidden, Clip, Lead, Held } = S.ActorFlags;
  const team = sampleTeam(W, [5, 0, 3]), block = { mode: 0, bracket: 50, teamA: [2, 1], pvpFlags: 0, duelId: 0x00070001, teamB: team,
    sumsA: [{ hp: 4000, mp: 200, stats: new Uint8Array(8).fill(33) }, { hp: 2147483647, mp: 0, stats: new Uint8Array(8).fill(255) }] };
  const seed = Uint8Array.from({ length: C.SEED_SIZE }, (_, i) => (i * 5 + 1) & 0xff);
  const save = Uint8Array.from({ length: C.SAVE_SIZE }, (_, i) => (i >> 9) % 3 ? 0 : (i * 11) & 0xff);
  const command = (actor, groups) => { const b = new Uint8Array(0x48); b[0] = actor; b[3] = groups; for (let i = 4; i < 0x48; i++) b[i] = (i * 13) & 0xff; return hex(b); };
  const sums = { hp: 1234, mp: 56 };
  return {
    pose: {
      read(b) {
        const p = lib.wander.decodePose(b), c = lib['pose-caps'].readPoseCaps(b);
        if (!p) return null;
        const { caps, caps2, possessSlot, possessKey } = c ?? { caps: 0, caps2: 0, possessKey: 0 };
        return { ...p, caps, caps2, slot: possessKey ? possessSlot : null, key: possessKey || null };
      },
      write: p => p.key ? null : C.encodePose(p, { model: p.model, gait: p.gait, capabilities: p.caps, capabilities2: p.caps2 }),
      samples: [
        { tick: 1, room: 133, x: 1.5, y: -2.25, z: 99999, facing: -3.140625, speed: 120.5, anim: 3, state: 5, model: 0x20f8, gait: 60, caps: 0x46, caps2: 0x48 },
        { tick: 0xffffffff, room: 65535, x: 0, y: 0, z: 0, facing: 0, speed: 0, anim: 0, state: 0, model: 0, gait: -1, caps: 0, caps2: 0 },
        { tick: 2, room: 7, x: -1, y: 0.5, z: 3, facing: 1, speed: 2000, anim: 0, state: 64, model: 1, gait: 200, caps: 0x80, caps2: 0 },
      ],
    },
    mark: {
      read: b => lib.mapmark.readMark(b), write: m => lib.mapmark.writeMark(m),
      samples: [
        { op: 0, style: 1, ttl_s: 8, seq: 65535, room: 133, x: -1.5, y: 2.5, z: 100000, snap_kind: 1, snap_id: 0x1234 },
        { op: 1, style: 0, ttl_s: 0, seq: 1, room: 0, x: 0.25, y: 0, z: 0, snap_kind: 0, snap_id: 0 },
        { op: 2, style: 0, ttl_s: 0, seq: 2, room: 65535, x: 0, y: 0, z: 0, snap_kind: 255, snap_id: 65535 },
      ],
    },
    fiend: {
      read(b) {
        try {
          const kind = b[0];
          if (kind === F.KIND.Zone) return { kind, ...F.readZone(b) };
          if (kind === F.KIND.Carry) return { kind, formation: F.readCarry(b) };
          if (kind === F.KIND.Spawn) { const id = F.acceptSpawn(1, 1, false, b); return id == null ? null : { kind, id }; }
          const { room, fiends, target } = F.readTargetedSet(b);
          return { kind, room, fiends: fiends.map(row), ...(kind === F.KIND.TargetedSet ? { target } : {}) };
        } catch { return null; }
      },
      write: m => m.kind === F.KIND.Zone ? F.writeZone(m.room, m.map, m.formations) : m.kind === F.KIND.Carry ? F.writeCarry(m.formation)
        : m.kind === F.KIND.Spawn ? null // (it writes one inside its own fiend host only)
          : F.writeSet(m.room, m.fiends.map(fiend), m.target ?? 0),
      samples: [
        { kind: 1, room: 133, fiends: [{ id: 65535, label: 0x00460005, x: 10.5, y: -4, z: 1000, facing: 0.25, mood: 2, hunter: 0xfffffffe, hidden: false },
          { id: 0, label: 1, x: 0, y: 0, z: 0, facing: -3, mood: 0, hunter: 0, hidden: true }] },
        { kind: 6, room: 1, fiends: [{ id: 3, label: 7, x: 1, y: 2, z: 3, facing: 1.5, mood: 4, hunter: 9, hidden: false }], target: 7 },
        { kind: 1, room: 9, fiends: [] },
        { kind: 4, room: 133, map: 70, formations: [{ formation: 5, weight: 255 }, { formation: 0, weight: 1 }] },
        { kind: 5, formation: 0xff },
      ],
    },
    scene: {
      read(b) {
        const f = S.readFrame(b);
        return f && { tick: f.tick, room: f.room, ended: f.end, rows: f.actors.map(a => ({ slot: a.slot, id: a.key, x: a.x, y: a.y, z: a.z, yaw: a.facing,
          motion: a.motion, frame: a.frame / 256, hidden: (a.flags & Hidden) !== 0, clip: (a.flags & Clip) !== 0, lead: (a.flags & Lead) !== 0,
          held: (a.flags & Held) !== 0, clip_start: a.cs / 256, clip_end: a.ce / 256, loops: a.loops, serial: a.serial })) };
      },
      write: f => S.writeFrame({ tick: f.tick, room: f.room, flags: f.ended ? S.SceneFlags.End : 0, actors: f.rows.map(a => ({ slot: a.slot, key: a.id, x: a.x, y: a.y, z: a.z,
        facing: a.yaw, motion: a.motion, frame: a.frame * 256, flags: set(a.hidden) * Hidden + set(a.clip) * Clip + set(a.lead) * Lead + set(a.held) * Held,
        cs: a.clip_start * 256, ce: a.clip_end * 256, loops: a.loops, serial: a.serial })) }),
      samples: [
        { tick: 1234567, room: 133, ended: false, rows: [
          { slot: 0, id: 0x0001, x: 1.5, y: 2.5, z: -3.5, yaw: 0.75, motion: 0x10011040, frame: 12.5, hidden: false, clip: true, lead: true, held: false, clip_start: 0, clip_end: 40, loops: 3, serial: 255 },
          { slot: 127, id: 0x20f8, x: -99999, y: 0, z: 0, yaw: -8, motion: 0xffffffff, frame: 0, hidden: true, clip: false, lead: false, held: false, clip_start: 0, clip_end: 0, loops: 0, serial: 0 },
          { slot: 9, id: 5, x: 0, y: 0, z: 0, yaw: 0, motion: 7, frame: 29, hidden: false, clip: true, lead: false, held: true, clip_start: 10, clip_end: 30, loops: 0, serial: 1 }] },
        { tick: 0, room: 0, ended: true, rows: [] },
      ],
    },
    battle: {
      read(b) {
        if (b.length === C.SIZES.cmd) { const c = C.decodeCmd(b); return c && { kind: 'command', battle: c.battleId, turn: c.turn, actor: c.actor, block: hex(c.block), gil: c.gil }; }
        const m = C.decodeSmall(b), [kind, [, one, two] = []] = Object.entries(SMALL).find(([, [k]]) => k === m?.kind) ?? [];
        return kind ? { kind, battle: m.battleId, ...(one && { [one]: m.a, [two]: m.b }) } : null;
      },
      write(m) {
        if (m.kind === 'command') return C.encodeCmd({ battleId: m.battle, turn: m.turn, actor: m.actor, block: unhex(m.block), gil: m.gil });
        const [kind, one, two] = SMALL[m.kind];
        return C.encodeSmall(kind, m.battle, one ? m[one] : 0, two ? m[two] : 0);
      },
      samples: [
        { kind: 'ready', battle: 0xffffffff }, { kind: 'go', battle: 1 }, { kind: 'hash', battle: 7, turn: 300, hash: 0xdeadbeef },
        { kind: 'end', battle: 7, result: 1, hash: 0x80000000 }, { kind: 'dropped', battle: 7, reason: 9, detail: 0 }, { kind: 'seat', battle: 7, from: 12, to: 34 },
        { kind: 'command', battle: 7, turn: 1, actor: 0, block: command(0, 1), gil: 0 }, { kind: 'command', battle: 7, turn: 65536, actor: 0x14, block: command(0x14, 3), gil: -2147483647 },
      ],
    },
    limit: {
      read(b) { const m = C.decodeLimit(b); return m && { battle: m.battleId, chr: m.chr, seq: m.seq, count: m.count, x: m.x, y: m.y }; },
      write: m => limit.encodeLimit({ ...m, battleId: m.battle }),
      samples: [{ battle: 9, chr: 0, seq: 1, count: 1, x: 3.25, y: 1.5 }, { battle: 9, chr: 5, seq: 77, count: 16, x: 0, y: 0 }],
    },
    reel: {
      read(b) { const m = C.decodeReel(b); return m && { battle: m.battleId, chr: m.chr, seq: m.seq, symbols: [...m.symbols], time: m.time, start: m.start, brnd: m.brnd }; },
      write: m => limit.encodeReel({ ...m, battleId: m.battle, symbols: Uint8Array.from(m.symbols) }),
      samples: [{ battle: 9, chr: 4, seq: 2, symbols: [0, 1, 2, 3, 4, 5, 10, 10, 10, 255, 255, 255], time: 12.5, start: 20, brnd: Array.from({ length: 68 }, (_, i) => 0xffffffff - i) }],
    },
    duel: {
      read(b) {
        const m = W.tryReadDuel(b);
        if (!m) return null;
        const { team: t, starterId: starter, recipeVersion: recipe, ...rest } = m;
        return { ...rest, ...(starter !== undefined && { starter, recipe }), ...(t && { n: t.records.length, team: hex(W.teamToBytes(t)) }) };
      },
      write: m => W.writeDuel({ ...m, starterId: m.starter, recipeVersion: m.recipe, ...(m.team && { team: W.tryReadTeam(unhex(m.team)) }) }, deflate),
      samples: [
        { kind: 1, id: 0xffff0001, to: 0xfffffffe, mode: 0, bracket: 50, flags: 1, starter: 255, recipe: 65535 }, { kind: 2, id: 1, starter: 0, recipe: 0 },
        { kind: 3, id: 1, reason: 8 }, { kind: 4, id: 1, seq: 5, chr: 255 }, { kind: 6, id: 1 }, { kind: 7, id: 0xffffffff },
        { kind: 5, id: 1, n: 3, team: hex(W.teamToBytes(team)) },
      ],
    },
    block: {
      read(b) {
        const m = W.tryReadBlock(b);
        return m && { mode: m.mode, bracket: m.bracket, id: m.duelId, chars: m.teamA, flags: m.pvpFlags, sums: m.sumsA.map(g => ({ hp: g.hp, mp: g.mp, stats: [...g.stats] })),
          team: { records: m.teamB.records.map(r => ({ chr: r.chr, hp: r.sums.hp, mp: r.sums.mp, stats: [...r.sums.stats] })) }, raw: hex(W.blockToBytes(m)) };
      },
      write: m => unhex(m.raw), // (the web client's own bytes for what it read: a block has parts that FFXU keeps as they are)
      samples: [hex(W.blockToBytes(block)), hex(W.blockToBytes({ ...block, bracket: 0, teamA: [6], sumsA: [{ ...sums, stats: new Uint8Array(8) }] }))],
    },
    start: { // FFXU reads and writes this one in C# (StartCodec), not in Lua. `save` is the block's SHA-256: it has 26 KB
      async read(b) {
        const s = await C.decodeStart(b, (packed, size) => new Uint8Array(inflateRawSync(packed, { maxOutputLength: size })));
        if (!s.ok) return null;
        const again = C.encodeStart({ ...s, opponent: s.opponent ? W.blockToBytes(s.opponent) : null }, deflate.deflateRaw);
        return { battle: s.battleId, label: s.label, flags: s.flags, rules: s.rules, seats: s.seats, a: s.a, b: s.b, seed: hex(s.seed),
          save: createHash('sha256').update(s.save).digest('hex'), opponent: s.opponent ? hex(W.blockToBytes(s.opponent)) : '', raw: hex(again) };
      },
      write: m => unhex(m.raw),
      samples: [ // a shared battle, and a duel: only the six picked have a seat
        { label: 0x00460005, flags: C.START.Random | C.START.TakeTurns, rules: 0x83, a: 1, b: 2, seats: i => i < 18 ? 7 + i % 2 : 0 },
        { label: 0x01a90005, flags: C.START.Scripted, rules: C.RULES_PVP | 0x83, a: 0, b: 0, opponent: W.blockToBytes(block), seats: i => ({ 1: 7, 2: 7, 0: 9, 3: 9, 5: 9 }[i] ?? 0) },
      ].map(s => hex(C.encodeStart({ ...s, battleId: 7, seed, save, seats: Array.from({ length: C.SEAT_COUNT }, (_, i) => s.seats(i)) }, deflate.deflateRaw))),
    },
  };
}

// The rules of who commands whom, asked of the web client with the same seats and the same turns.
function rules(lib, { seats, host, take_turns: turns, me, asks, points }) {
  const { cmdBattle, SLOT } = lib['coop-cmd'], flags = turns ? lib['coop-cmd'].TAKE_TURNS : 0;
  const battle = () => cmdBattle({ battleId: 1, seats, flags });
  const may = asks.map(([actor, from]) => {
    const block = new Uint8Array(0x48);
    block[0] = actor;
    return battle().receive({ battleId: 1, turn: 1, actor, block, gil: 0 }, from, host) !== 'not-seat';
  });
  const one = battle();
  let turn = 0;
  const whose = points.map(([at, actor]) => {
    if (at !== turn) one.counted(turn = at, actor);
    one.begins(actor, me);
    return actor <= SLOT.PARTY_LAST ? one.owner(actor) : one.state.seats[actor];
  });
  return { may, whose };
}

async function codec() {
  const lib = await web('wander', 'pose-caps', 'mapmark', 'fiend-wire', 'scene-mirror', 'coop', 'coop-cmd', 'coop-host', 'coop-limit', 'pvp-wire');
  const kinds = codecs(lib), ask = JSON.parse(readFileSync(0, 'utf8')), wrote = [];
  const read = [];
  for (const { name, kind, hex: text } of ask.cases ?? []) {
    if (!kinds[kind]) wrong(`no codec for ${kind}`);
    const fields = await kinds[kind].read(unhex(text)), again = fields && kinds[kind].write(fields);
    read.push({ name, kind, fields, hex: again && hex(again) });
  }
  for (const [kind, { samples, read: reader, write }] of ask.samples === false ? [] : Object.entries(kinds)) {
    for (const [i, sample] of samples.entries()) {
      // (a sample is fields, or for a block and a Start the web client's bytes: then its own reading of them)
      const bytes = typeof sample === 'string' ? unhex(sample) : write(sample);
      wrote.push({ name: `${kind} ${i + 1}`, kind, fields: await reader(bytes), hex: hex(bytes) });
    }
  }
  // (which parity rules a web host's battle has with these others in the room, when it knows both itself)
  const both = lib.coop.POSE_CAP.ParityRules | lib.coop.POSE_CAP.ParityRules2;
  const rooms = (ask.rooms ?? []).map(others => lib['coop-host'].parityRules({ local: both, others }));
  process.stdout.write(plain({ read, wrote, rooms, rules: (ask.rules ?? []).map(asked => rules(lib, asked)) }));
}

const [role, ...rest] = process.argv.slice(2);
const roles = { smoke, host, bot, judge, codec };
if (!Object.hasOwn(roles, role ?? '')) wrong(`a role: ${Object.keys(roles).join(', ')}`);
await roles[role](rest);
