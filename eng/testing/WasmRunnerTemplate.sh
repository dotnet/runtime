#!/usr/bin/env bash

# SetCommands defined in eng\testing\tests.wasm.targets
[[SetCommands]]
[[SetCommandsEcho]]

export PATH="$HOME/.jsvu/bin:$PATH"

EXECUTION_DIR=$(dirname $0)
if [[ -n "$3" ]]; then
	SCENARIO=$3
fi

if [[ "$SCENARIO" == "WasmTestOnSafari" || "$SCENARIO" == "wasmtestonsafari" ]]; then
	if [[ "$(uname -s)" != "Darwin" ]]; then
		echo "WasmTestOnSafari is only supported on macOS"
		exit 1
	fi
fi

if [[ -z "$HELIX_WORKITEM_UPLOAD_ROOT" ]]; then
	XHARNESS_OUT="$EXECUTION_DIR/xharness-output"
else
	XHARNESS_OUT="$HELIX_WORKITEM_UPLOAD_ROOT/xharness-output"
fi

if [[ -n "$XHARNESS_CLI_PATH" ]]; then
	# When running in CI, we only have the .NET runtime available
	# We need to call the XHarness CLI DLL directly via dotnet exec
	HARNESS_RUNNER="dotnet exec $XHARNESS_CLI_PATH"
else
	HARNESS_RUNNER="dotnet xharness"
fi

if [[ -z "$XHARNESS_COMMAND" ]]; then
	if [[ "$SCENARIO" == "WasmTestOnFirefox" || "$SCENARIO" == "wasmtestonfirefox" ]]; then
		XHARNESS_COMMAND="test-browser"
	elif [[ "$SCENARIO" == "WasmTestOnChrome" || "$SCENARIO" == "wasmtestonchrome" ]]; then
		XHARNESS_COMMAND="test-browser"
	elif [[ "$SCENARIO" == "WasmTestOnSafari" || "$SCENARIO" == "wasmtestonsafari" ]]; then
		XHARNESS_COMMAND="test-browser"
	else
		XHARNESS_COMMAND="test"
	fi
fi

if [[ "$XHARNESS_COMMAND" == "test" ]]; then
    if [[ -z "$JS_ENGINE" ]]; then
		JS_ENGINE="--engine=V8"
	fi
	if [[ -z "$MAIN_JS" ]]; then
		MAIN_JS="--js-file=test-main.mjs"
	fi

	if [[ -z "$JS_ENGINE_ARGS" ]]; then
		JS_ENGINE_ARGS="--engine-arg=--stack-trace-limit=1000"
	fi
else
	if [[ "$SCENARIO" == "WasmTestOnChrome" || "$SCENARIO" == "wasmtestonchrome" ]]; then
		if [[ -z "$BROWSER_PATH" && "$(uname -s)" == "Darwin" && -n "$HELIX_CORRELATION_PAYLOAD" ]]; then
			BROWSER_PATH="--browser-path=$HELIX_CORRELATION_PAYLOAD/chrome-mac/Chromium.app/Contents/MacOS/Chromium"
		fi
		if [[ -z "$JS_ENGINE_ARGS" ]]; then
			JS_ENGINE_ARGS="--browser-arg=--js-flags=--stack-trace-limit=1000"
		fi
	elif [[ "$SCENARIO" == "WasmTestOnFirefox" || "$SCENARIO" == "wasmtestonfirefox" ]]; then
		if [[ -z "$JS_ENGINE" ]]; then
			JS_ENGINE="--browser=Firefox"
		fi
		if [[ -z "$JS_ENGINE_ARGS" ]]; then
			JS_ENGINE_ARGS="--browser-arg=-private-window"
		fi
	elif [[ "$SCENARIO" == "WasmTestOnSafari" || "$SCENARIO" == "wasmtestonsafari" ]]; then
		# safaridriver always drives the system Safari: no custom path, browser args or headless mode
		if [[ -z "$JS_ENGINE" ]]; then
			JS_ENGINE="--browser=Safari"
		fi
		IS_SAFARI=true
	fi
fi

if [[ -z "$XHARNESS_ARGS" ]]; then
	XHARNESS_ARGS="$JS_ENGINE $JS_ENGINE_ARGS $BROWSER_PATH $MAIN_JS"
fi

if [[ -n "$PREPEND_PATH" ]]; then
    export PATH=$PREPEND_PATH:$PATH
fi

if [[ -n "$XUNIT_RANDOM_ORDER_SEED" ]]; then
    WasmXHarnessRuntimeArgs="${WasmXHarnessRuntimeArgs} --setenv=XUNIT_RANDOM_ORDER_SEED=${XUNIT_RANDOM_ORDER_SEED}"
fi

echo PATH=$PATH
echo EXECUTION_DIR=$EXECUTION_DIR
echo SCENARIO=$SCENARIO
echo XHARNESS_OUT=$XHARNESS_OUT
echo XHARNESS_CLI_PATH=$XHARNESS_CLI_PATH
echo HARNESS_RUNNER=$HARNESS_RUNNER
echo XHARNESS_COMMAND=$XHARNESS_COMMAND
echo MAIN_JS=$MAIN_JS
echo JS_ENGINE=$JS_ENGINE
echo JS_ENGINE_ARGS=$JS_ENGINE_ARGS
echo BROWSER_PATH=$BROWSER_PATH
echo XHARNESS_ARGS=$XHARNESS_ARGS

if [[ "$IS_SAFARI" == "true" ]]; then
	# Safari allows only one WebDriver session per machine, so serialize runs across test projects and worktrees
	SAFARI_LOCKDIR=/tmp/wasmtestonsafari.lock
	while ! mkdir "$SAFARI_LOCKDIR"; do
		echo "Waiting for another Safari test run to release $SAFARI_LOCKDIR"
		sleep 5
	done
	trap 'rmdir "$SAFARI_LOCKDIR"' EXIT
fi

function _buildAOTFunc()
{
	local projectFile=$1
	local binLog=$2
	shift 2

	time dotnet msbuild $projectFile /bl:$binLog $*
	local buildExitCode=$?

	echo "\n** Performance summary for the build **\n"
	dotnet msbuild $binLog -clp:PerformanceSummary -v:q -nologo
	if [[ "$(uname -s)" == "Linux" && $buildExitCode -ne 0 ]]; then
		echo "\nLast few messages from dmesg:\n"
		local lastLines=`dmesg | tail -n 20`
		echo $lastLines

		if [[ "$lastLines" =~ "oom-kill" ]]; then
			return 9200 # OOM
		fi
	fi

	echo
	echo

    if [[ $buildExitCode -ne 0 ]]; then
        return 9100 # aot build failure
    fi

	return 0
}


pushd $EXECUTION_DIR

# ========================= BEGIN Test Execution ============================= 
echo ----- start $(date) ===============  To repro directly: ===================================================== 
echo pushd $EXECUTION_DIR
# RunCommands defined in eng\testing\tests.wasm.targets
[[RunCommandsEcho]]
echo popd
echo ===========================================================================================================
pushd $EXECUTION_DIR
# RunCommands defined in eng\testing\tests.wasm.targets
[[RunCommands]]
_exitCode=$?
popd
echo ----- end $(date) ----- exit code $_exitCode ----------------------------------------------------------

echo "XHarness artifacts: $XHARNESS_OUT"

exit $_exitCode
