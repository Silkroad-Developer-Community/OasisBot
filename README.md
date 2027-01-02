# BEWARE

This branch introduces many breaking features, breaks the previous usage flow, promises no migrations.

## What's done

- Removed SDUI/WinForms, replacing them with the Manager/Worker architecture and web dashboard
- Removed the ability to boot multiple accounts off of a single profile to isolate and pin down the flows
- Removed Command Center
- Enhanced views: training, skills, protection, party, inventory, items, chat, and an enhanced map with POIs, navmesh, NPC interactions, teleports
- Improved item and skill data handling, including info parsers moved into the manager, item context/search improvements, and map POI extraction from media files
- Copyright date cleanup across projects

## What's added

- Improved CLI/Python support with script arguments for agents to go crazy
- Audio hook support, dark titlebar handling
- Clientless-to-client support, including attachment/return flow and manual-disconnect autologin suppression
- New Leveling and Quality of Life plugin
- Quest interactions
- Game option edits
- Skill ID fixes
- Custom mob groups
- Dynamic town paths
- Training keybinds

## What's fixed

- Background rendering continuing after initial spawn
- Cooldown fixes
- Pathing fixes
- COS pickups

## What's missing

- Testing
  - Only tested on vSRO/RuSro, though nothing is and hardcoded but may need slight adjustments across different versions
  - Didn't check party buffing flows, item filtration, plugin system
  - Have to set some of the settings of grab pet client side
- No Alchemy, Trade, Lure, Quest, Server info, Proxy views, Alarms, Pending logins yet
- No login encryption (blowfish is removed, a safer method later)
- No WebView2/Tray integration
- No localization
- No docs
- No migration

<br>

- General polish, looks like average slop
- Better protocols for communication can be used if manager is not to be hosted and connected elsewhere
- Basic SQLite switch, didn't dwell as @Day4Date has more progress on it
- No navmesh aware movement

## Web endpoints

### Dashboard / assets

- GET /
- GET /favicon.ico
- GET /assets/{file}
- GET /assets/{folder}/{file}
- GET /assets/{section}/{folder}/{file}
- GET /assets/{section}/{folder}/{subfolder}/{file}

### Clients / profiles / autologin

- GET /v1/clients
- POST /v1/clients
- POST /v1/clients/available-languages
- PUT /v1/clients/{name}
- DELETE /v1/clients/{name}
- GET /v1/clients/{name}/options
- PUT /v1/clients/{name}/options
- GET /v1/profiles
- POST /v1/profiles
- PUT /v1/profiles/{profile}
- DELETE /v1/profiles
- GET /v1/profiles/{profile}/autologin
- POST /v1/autologin
- PUT /v1/autologin
- GET /v1/profiles/{profile}/logs
- PUT /v1/profiles/{profile}/volume

### Sessions / manager control

- GET /v1/sessions
- POST /v1/sessions
- DELETE /v1/sessions/{id}
- POST /v1/sessions/{id}/actions/{action}
- GET /v1/profiles/{profile}/state
- POST /v1/profiles/{profile}/auth-prompt
- GET /v1/profiles/{profile}/character-portrait/{portrait}
- POST /v1/scripts/execute
- GET /v1/python/functions
- GET /v1/settings/custom-css
- PUT /v1/settings/custom-css
- GET /v1/settings/streamer-mode
- PUT /v1/settings/streamer-mode
- POST /v1/shutdown
- POST /v1/restart
- POST /v1/cache/delete-and-restart

### Navigation / navmesh

- POST /v1/navigation/path
- GET /v1/navmesh/generate
- POST /v1/navmesh/generate
- POST /v1/navmesh/cache/ensure

### Map

- GET /v1/profiles/{profile}/map
- GET /v1/profiles/{profile}/map/player-details
- GET /v1/profiles/{profile}/map/entity/{uid}
- POST /v1/profiles/{profile}/map/move
- POST /v1/profiles/{profile}/map/path
- POST /v1/profiles/{profile}/map/navpath
- GET /v1/profiles/{profile}/map/static-points
- GET /v1/profiles/{profile}/map/sector/{x}/{y}
- GET /v1/profiles/{profile}/map/overview/{gx}/{gy}
- GET /v1/profiles/{profile}/map/dungeons
- POST /v1/profiles/{profile}/map/navmesh
- POST /v1/profiles/{profile}/map/return-point
- POST /v1/profiles/{profile}/map/set-return-point
- POST /v1/profiles/{profile}/map/training-area
- POST /v1/profiles/{profile}/map/teleport
- POST /v1/profiles/{profile}/map/stop
- GET /v1/profiles/{profile}/map/npc-shop/{code}
- GET /v1/profiles/{profile}/map/npc-supplies/{code}
- POST /v1/profiles/{profile}/map/npc-supplies/claim
- POST /v1/profiles/{profile}/map/npc-open
- POST /v1/profiles/{profile}/map/npc-buy
- POST /v1/profiles/{profile}/map/npc-storage

Note: `POST /v1/profiles/{profile}/map/navpath` calculates the route in the Manager using the navmesh pathfinder, while `POST /v1/profiles/{profile}/map/path` delegates to the worker's navlink pathfinder.

### Skills / leveling / training

- GET /v1/profiles/{profile}/skills
- PUT /v1/profiles/{profile}/skills
- POST /v1/profiles/{profile}/skills/cast
- POST /v1/profiles/{profile}/skills/resolve
- GET /v1/profiles/{profile}/skills/info/{skillId}
- GET /v1/profiles/{profile}/skills/icon/{skillId}
- GET /v1/profiles/{profile}/leveling
- PUT /v1/profiles/{profile}/leveling
- GET /v1/profiles/{profile}/leveling/tree
- POST /v1/profiles/{profile}/leveling/skills/learn
- POST /v1/profiles/{profile}/leveling/mastery/raise
- GET /v1/profiles/{profile}/leveling/mastery-icon/{masteryId}
- GET /v1/profiles/{profile}/leveling/group-icon/{masteryId}/{page}/{row}
- GET /v1/profiles/{profile}/training
- PUT /v1/profiles/{profile}/training
- GET /v1/profiles/{profile}/training/position
- GET /v1/profiles/{profile}/monsters

### Inventory / items / pets

- GET /v1/profiles/{profile}/inventory
- PUT /v1/profiles/{profile}/inventory
- POST /v1/profiles/{profile}/inventory/action
- GET /v1/profiles/{profile}/inventory/icon/{itemId}
- GET /v1/profiles/{profile}/items
- PUT /v1/profiles/{profile}/items
- POST /v1/profiles/{profile}/items/search
- GET /v1/profiles/{profile}/items/shop-catalog
- GET /v1/profiles/{profile}/items/currency-icon/{paymentType}
- GET /v1/profiles/{profile}/items/info/{itemId}
- POST /v1/profiles/{profile}/items/info/{itemId}
- GET /v1/profiles/{profile}/items/rare-edge
- GET /v1/profiles/{profile}/pets
- POST /v1/profiles/{profile}/pets/action
- GET /v1/profiles/{profile}/pets/icon/{model}

### Party / protection / statistics / chat

- GET /v1/profiles/{profile}/party
- PUT /v1/profiles/{profile}/party/config/{section}
- PUT /v1/profiles/{profile}/party/config
- POST /v1/profiles/{profile}/party/invite
- POST /v1/profiles/{profile}/party/invite/respond
- POST /v1/profiles/{profile}/party/leave
- POST /v1/profiles/{profile}/party/banish
- POST /v1/profiles/{profile}/party/matching/create
- POST /v1/profiles/{profile}/party/matching/change
- POST /v1/profiles/{profile}/party/matching/delete
- POST /v1/profiles/{profile}/party/matching/join
- GET /v1/profiles/{profile}/party/matching/list
- GET /v1/profiles/{profile}/protection
- PUT /v1/profiles/{profile}/protection
- GET /v1/profiles/{profile}/statistics
- PUT /v1/profiles/{profile}/statistics
- GET /v1/profiles/{profile}/chat
- POST /v1/profiles/{profile}/chat/send

### Quests

- GET /v1/profiles/{profile}/quests
- GET /v1/profiles/{profile}/quests/available
- POST /v1/profiles/{profile}/quests/talk
- POST /v1/profiles/{profile}/quests/select
- POST /v1/profiles/{profile}/quests/accept-all
- POST /v1/profiles/{profile}/quests/region-accept-all
- POST /v1/profiles/{profile}/quests/region-complete-all
- POST /v1/profiles/{profile}/quests/reward

### Quality of life

- GET /v1/profiles/{profile}/quality-of-life
- PUT /v1/profiles/{profile}/quality-of-life

### Plugin endpoints

- GET /v1/manager/plugins
- GET /plugins/{pluginId}/assets/{file}
- GET /plugins/{pluginId}/assets/{folder}/{file}
- GET /plugins/{pluginId}/assets/{section}/{folder}/{file}
- GET /plugins/{pluginId}/assets/{section}/{folder}/{subfolder}/{file}
- Plus dynamic routes registered by manager plugins under `/v1/plugins/{pluginId}/` (GET/POST/PUT/DELETE).

## Worker command endpoints

Worker commands are newline-delimited JSON requests sent to the worker process over its stdin/stdout protocol.

### Built-in commands (`Application/OasisBot/Worker/WorkerHost.cs`)

- Inventory: inventory-use {slot}, inventory-use-reverse-scroll {slot} {mode} [teleportId], inventory-use-item {itemId}, inventory-sell {slot} {amount}, inventory-drop {slot}, inventory-move {sourceSlot} {destinationSlot} [amount], inventory-pet-deposit {slot} [petStorageSlot], inventory-pet-withdraw {slot} [inventorySlot], inventory-sort, inventory-equip {slot}, inventory-unequip {slot}, inventory-state
- Quests: quest-state, quest-available, quest-npc-talk {npcCode}, quest-npc-accept-all {npcCode} [questIdsCsv], quest-npc-complete-all {npcCode}, quest-npc-select {optionIndex}, quest-npc-reward {questId} [rewardItemId], quest-region-accept-all (aliases: quest-accept-all-region), quest-region-complete-all (aliases: quest-region-deliver-all, quest-region-give-all, quest-complete-all-region)
- Map NPC supplies: map-npc-supplies {npcCode}, map-npc-supplies-claim {npcCode} {rewardId}
- Pets: pet-state, pet-action {action} {petUid} [targetUid]
- Skills/leveling: learn-skill {skillId}, raise-mastery {masteryId} [levels], cast-skill {skillId}
- Client/session/bot control: client-volume {volume}, launch-client, launch-clientless, show, hide, go-clientless, attach-client, start-bot, stop-bot, disconnect, shutdown
- State/config: session-state, leveling-state, skills-state, training-position, training-report, reload-player-config, reload-global-config, reload-profile-catalog
- Python: python (script and args supplied in the worker request)

### Plugin commands

- `Plugins/OasisBot.Python/MapWorkerPlugin`: map-state, map-player-details, map-entity-details {uid}, map-move {mode} {x} {y} {region}, map-path {x} {y} {region} [no-teleport], map-teleport {npcUid} {targetId}, map-stop, map-return-point {pointId}, map-set-return-point {npcUid}, map-npc-open {code} {service}, map-npc-buy {code} {tab} {slot} {amount}, map-npc-storage {code} {deposit|withdraw} {sourceSlot} [destinationSlot]
- `Plugins/RSBot.Chat`: chat-state, chat-send {type} {base64Receiver} {base64Message}
- `Plugins/RSBot.Party`: party-state [filter], party-reload-config, party-invite {targetId}, party-invite-accept, party-invite-refuse, party-leave, party-banish {memberId}, party-matching-create, party-matching-change, party-matching-delete, party-matching-join {listingId}, party-matching-list [page]

## Python API (OasisBot module)

All API functions are merged into a single `OasisBot` module:

```python
import OasisBot
OasisBot.get_character()
```

The module is registered in `sys.modules["OasisBot"]`, and a stub is generated at:

```text
Data/Python/Plugins/OasisBot.pyi
```

Public methods from every `IPythonPlugin` are exported, excluding `Init` and property getters. Currently there are no name collisions.

### Config

- get_config_dir()
- get_config_path()
- get_log_dir()
- get_log_path()
- get_python_dir()
- get_plugin_dir()

### Core

- start_bot()
- stop_bot()
- send_server(opcode, data, encrypted=False)
- send_client(opcode, data, encrypted=False)
- send_chat(type, message, receiver=None)
- return_char()
- log(\*args)

### Entity

- get_pets()
- get_monsters()
- get_party()
- get_players()
- get_npcs()
- get_nearby_teleport_npc()
- teleport_with_npc(npcUid, targetId)
- get_character()
- get_position()
- get_active_skills()
- get_skills()
- get_mastery()

### Game data

- get_item_by_id(id)
- get_item_by_str(name)
- get_monster_by_id(id)
- get_monster_by_str(name)

### Inventory

- get_inventory()
- get_storage()
- get_guild_storage()
- get_pet_storage()
- get_job_pouch()
- GetFusingTranslation(magicOption, value) - exported public helper, not a normal scripting endpoint

### Navigation

- get_navlink_path(x, y, region)
- move_to_navlink(x, y, region)
- move_with_navlink(x, y, region)
- stop_navlink_move()
- is_navlink_moving()

### Quest

- get_quests()

### Training

- set_training_area(name)
- set_training_position(x, y, region, radius=30)
- set_training_script(path)
- get_training_area(name)
- get_training_areas()
- get_active_training_area()
- start_trace(name)
- stop_trace()
- move_to(x, y, region)
- get_training_script()

## Python global variables

There are no injected application globals such as `player`, `bot`, `game`, or `config`.

During `/v1/scripts/execute`, the runtime sets:

- `sys.argv` -> `["oasisbot", ...args]`
- `sys.stdout` / `sys.stderr` -> temporary `StringIO` buffer so `print()` output is captured

After execution, `sys.argv`, `sys.stdout`, and `sys.stderr` are restored. Scripts execute in the normal Python `__main__` context, so standard Python builtins and imports are available. Top-level definitions can persist across scripts in the same worker process, but that is not a documented API.

## Python plugin callbacks

Loaded Python plugins can define these lifecycle/event functions:

- on_load()
- on_unload()
- event_loop()
- on_enter_game()
- on_disconnect()
- on_teleported(state) - `1` = teleport start, `2` = teleport complete
- on_packet_from_client(opcode_hex, data_hex)
- on_packet_from_server(opcode_hex, data_hex)
- on_message_received(message, sender, type)

Plugin metadata variables read from plugin files:

- NAME
- DESCRIPTION
- AUTHOR
- VERSION
