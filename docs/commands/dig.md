# /dig

Attempt to break a block.

## Syntax

```text
/dig [<x> <y> <z>|stop]
```

## Forms

| Form | Meaning |
| --- | --- |
| `/dig` | break the block you are looking at |
| `/dig <x> <y> <z>` | break a specific block, or queue it while another dig runs |
| `/dig stop` | release the current block attack and clear the queue |

## Examples

Type these lines inside MCC. Replace names, coordinates, IDs, and paths with values from your installation.

```text
/dig
/dig 150 79 380
/dig stop
```

## Behavior and requirements

The bare command targets the looked-at block. The coordinate form targets a specific block. Terrain data, reach, game mode, selected tool, and protection rules affect success. MCC aims at any visible part of the block. If the block is out of reach or fully covered, MCC says so and does not dig.

While a dig is running, `/dig <x> <y> <z>` adds the block to a queue. Queued blocks are mined in order, and a block that cannot be reached or broken does not stop the ones after it.

The command starts mining and returns control so you can enter other commands. Use `/dig stop` to release the attack. MCC reports a block that did not break, such as bedrock or a block protected by the server. Looking away from the original block or moving it out of reach also releases the attack. Another block under the view does not replace the requested target. Caller cancellation and session shutdown also end it.

From Minecraft 1.21.11, piercing weapons follow their charged attack behavior. Holding the attack does not repeatedly mine the block. Switching to a regular tool allows ordinary mining to resume. The stop command releases the held input; vanilla can defer the mining-stop packet while a piercing weapon remains equipped.

MCC attempts a real server interaction. It does not directly edit the local world snapshot to claim that the block broke.

Declared game features: Terrain. Some forms also need a current game session or a compatible menu.

[All commands](index.md) · [Troubleshooting](../troubleshooting/index.md)
