import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { loadedFloatingPointSkill } from './routed-skill.mjs';

const skillText = readFileSync(new URL('../skills/floating-point/SKILL.md', import.meta.url), 'utf8');
const result = (toolName, content, success = true) => ({
    type: 'tool_result', data: { toolName, success, result: { content } },
});

test('accepts native floating-point activation', () => {
    assert.equal(loadedFloatingPointSkill([{ type: 'skill_activation', data: { name: 'floating-point' } }], skillText), true);
    assert.equal(loadedFloatingPointSkill([{ type: 'skill_activation', data: { name: 'numerics' } }], skillText), false);
});

test('accepts full file content from a view or shell result', () => {
    const numbered = skillText.trim().split(/\r?\n/).map((line, i) => `L${i + 1}:${line}`).join('\n');
    const windowsOutput = `Other output\n${skillText.trim()}\nMore output`.replace(/\r?\n/g, '\r\n');
    assert.equal(loadedFloatingPointSkill([result('view', numbered)], skillText), true);
    assert.equal(loadedFloatingPointSkill([result('powershell', windowsOutput)], skillText), true);
    assert.equal(loadedFloatingPointSkill([result('bash', skillText)], skillText), true);
});

test('rejects partial, failed, and path-only results', () => {
    assert.equal(loadedFloatingPointSkill([result('view', 'L1:---')], skillText), false);
    assert.equal(loadedFloatingPointSkill([result('view', skillText.trim().split(/\r?\n/).slice(0, -1).join('\n'))], skillText), false);
    assert.equal(loadedFloatingPointSkill([result('powershell', skillText, false)], skillText), false);
    assert.equal(loadedFloatingPointSkill([result('powershell', '.github\\skills\\floating-point\\SKILL.md')], skillText), false);
    assert.equal(loadedFloatingPointSkill([{ type: 'assistant_message', data: { content: skillText } }], skillText), false);
});
