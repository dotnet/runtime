import js from "@eslint/js";
import globals from "globals";
import tsPlugin from "@typescript-eslint/eslint-plugin";

export default [
    {
        ignores: [
            "**/node_modules/**",
            "**/bin/**",
            "**/obj/**",
            "**/dotnet.d.ts",
        ],
    },
    js.configs.recommended,
    ...tsPlugin.configs["flat/recommended"],
    {
        linterOptions: {
            reportUnusedDisableDirectives: "off",
        },
    },
    {
        files: ["**/*.{js,ts}"],
        languageOptions: {
            ecmaVersion: 2021,
            sourceType: "module",
            globals: {
                ...globals.browser,
                ...globals.es2021,
                ...globals.node,
            },
        },
        rules: {
            "@typescript-eslint/no-empty-object-type": "off",
            "@typescript-eslint/no-explicit-any": "off",
            "@typescript-eslint/no-non-null-assertion": "off",
            "@typescript-eslint/no-loss-of-precision": "off",
            "@typescript-eslint/no-unsafe-function-type": "off",
            "@typescript-eslint/no-wrapper-object-types": "off",
            "indent": [
                "error",
                4,
                {
                    SwitchCase: 1,
                    "ignoredNodes": ["VariableDeclaration[declarations.length=0]"],
                },
            ],
            "no-multi-spaces": ["error"],
            "no-console": ["error"],
            "arrow-spacing": ["error"],
            "block-spacing": ["error"],
            "comma-spacing": ["error"],
            "quotes": ["error", "double"],
            "semi": ["error", "always"],
            "brace-style": ["error"],
            "eol-last": ["error"],
            "space-before-blocks": ["error"],
            "semi-spacing": ["error"],
            "keyword-spacing": ["error"],
            "no-trailing-spaces": ["error"],
            "object-curly-spacing": ["error", "always"],
            "array-bracket-spacing": ["error"],
            "space-infix-ops": ["error"],
            "func-call-spacing": ["error", "never"],
            "space-before-function-paren": ["error", {
                "anonymous": "always",
                "named": "never",
                "asyncArrow": "always",
            }],
        },
    },
    {
        files: ["libs/System.Native.Browser/libSystem.Native.Browser.extpost.js"],
        rules: {
            // Emscripten's post-js shim intentionally initializes fetch from its global.
            "no-useless-assignment": "off",
        },
    },
];
