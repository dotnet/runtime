import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

function normalizeText(text) {
    return `\n${text.replaceAll('\r\n', '\n').trim()}\n`;
}

export function loadedFloatingPointSkill(events, skillText) {
    const expected = normalizeText(skillText);
    for (const event of events) {
        if (event.type === 'skill_activation' && event.data?.name === 'floating-point') {
            return true;
        }
        if (event.type !== 'tool_result' || event.data?.success !== true) {
            continue;
        }
        const content = event.data.result?.content;
        if (typeof content !== 'string') {
            continue;
        }
        const text = event.data.toolName === 'view' ? content.replace(/^L\d+:/gm, '') : content;
        if (normalizeText(text).includes(expected)) {
            return true;
        }
    }
    return false;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const input = JSON.parse(readFileSync(process.env.EVALUATE_GRADER_INPUT, 'utf8'));
    const skillText = readFileSync(process.argv[2], 'utf8');
    const passed = loadedFloatingPointSkill(input.trajectory.events, skillText);
    console.log(JSON.stringify({
        name: 'loaded-routed-floating-point-skill',
        kind: 'code',
        passed,
        score: Number(passed),
        evidence: passed
            ? 'Native floating-point skill activation or full skill text in successful tool output'
            : 'No native floating-point skill activation or full skill text in successful tool output',
    }));
}
