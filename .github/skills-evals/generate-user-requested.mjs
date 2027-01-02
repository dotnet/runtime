import { mkdirSync, readdirSync, readFileSync, writeFileSync, existsSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const sourceRoot = path.dirname(fileURLToPath(import.meta.url));
const args = process.argv.slice(2);
const toolDirIndex = args.indexOf('--tool-dir');
const toolDir = path.resolve(toolDirIndex >= 0 ? args.splice(toolDirIndex, 2)[1] : path.join(sourceRoot, '..', 'workflows', 'evals'));

if (args.length !== 1) {
    console.error('Usage: node generate-user-requested.mjs <output-directory> [--tool-dir <eval-toolchain-directory>]');
    process.exit(2);
}

const outputRoot = path.resolve(args[0]);
const { parse, stringify } = createRequire(path.join(toolDir, 'package.json'))('yaml');

function toPosix(value) {
    return value.replaceAll('\\', '/');
}

function rebaseFiles(environment, sourceDir, outputDir) {
    for (const file of environment?.files ?? []) {
        file.src = toPosix(path.relative(outputDir, path.resolve(sourceDir, file.src)));
    }
}

const evals = readdirSync(sourceRoot, { withFileTypes: true })
    .filter(entry => entry.isDirectory() && existsSync(path.join(sourceRoot, entry.name, 'eval.yaml')))
    .map(entry => entry.name)
    .sort();

for (const skill of evals) {
    const sourceDir = path.join(sourceRoot, skill);
    const outputDir = path.join(outputRoot, skill);
    const spec = parse(readFileSync(path.join(sourceDir, 'eval.yaml'), 'utf8'));

    spec.name = `${spec.name}-user-requested`;
    spec.description = `${spec.description.replace(/\.$/, '')} when the user requests the skill.`;
    rebaseFiles(spec.environment, sourceDir, outputDir);

    for (const stimulus of spec.stimuli) {
        stimulus.prompt = `Please invoke the \`${skill}\` skill before answering.\n\n${stimulus.prompt}`;
        rebaseFiles(stimulus.environment, sourceDir, outputDir);
    }

    mkdirSync(outputDir, { recursive: true });
    writeFileSync(path.join(outputDir, 'eval.yaml'), stringify(spec, { lineWidth: 0 }));
}

// Vally requires at least two variants, so keep the source baseline and add `requested`, which
// reuses the `skilled` environment; run it with `--variant requested`.
function writeExperiment(fileName) {
    const experiment = parse(readFileSync(path.join(sourceRoot, fileName), 'utf8'));
    const rebase = variant => ({
        environment: {
            ...variant.environment,
            skills: variant.environment.skills.map(skill => toPosix(path.relative(outputRoot, path.resolve(sourceRoot, skill)))),
        },
    });

    experiment.name = `${experiment.name}-user-requested`;
    experiment.variants = {
        baseline: rebase(experiment.variants.baseline),
        requested: rebase(experiment.variants.skilled),
    };
    writeFileSync(path.join(outputRoot, fileName), stringify(experiment, { lineWidth: 0 }));
}

writeExperiment('experiment.yaml');
writeExperiment('area-experiment.yaml');
