// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <eventpipe/ep-rt-config.h>

#ifdef ENABLE_PERFTRACING
#include <eventpipe/ep-types.h>
#include <eventpipe/ep.h>
#include <eventpipe/ep-event.h>
#include <eventpipe/ep-session.h>
#include <eventpipe/ep-stack-contents.h>
#include <eventpipe/ep-rt.h>
#include "threadsuspend.h"
#ifdef FEATURE_PGO
#include "pgo.h"
#endif
#if defined(FEATURE_PGO) && defined(PERFTRACING_DISABLE_THREADS)
#include "eventtrace.h"
#endif

ep_rt_lock_handle_t _ep_rt_coreclr_config_lock_handle;
CrstStatic _ep_rt_coreclr_config_lock;

thread_local EventPipeCoreCLRThreadHolderTLS EventPipeCoreCLRThreadHolderTLS::g_threadHolderTLS;

ep_char8_t *volatile _ep_rt_coreclr_diagnostics_cmd_line;

#ifndef TARGET_UNIX
uint32_t *_ep_rt_coreclr_proc_group_offsets;
#endif

/*
 * Forward declares of all static functions.
 */

static
StackWalkAction
stack_walk_callback (
	CrawlFrame *frame,
	EventPipeStackContents *stack_contents);

static
void
walk_managed_stack_for_threads (
	ep_rt_thread_handle_t sampling_thread,
	EventPipeEvent *sampling_event);

static
StackWalkAction
stack_walk_callback (
	CrawlFrame *frame,
	EventPipeStackContents *stack_contents)
{
	STATIC_CONTRACT_NOTHROW;
	EP_ASSERT (frame != NULL);
	EP_ASSERT (stack_contents != NULL);

	// Get the IP.
	UINT_PTR control_pc = (UINT_PTR)frame->GetRegisterSet ()->ControlPC;
	
	if (!frame->IsFrameless() && frame->GetFrame()->GetFrameIdentifier() == FrameIdentifier::PrestubMethodFrame) {
		// At the PrestubMethodFrame, the ControlPC is not valid. Since the eventpipe stackwalk is actually only based on the ip, skip this frame.
		return SWA_CONTINUE;
	}
	if (control_pc == 0) {
#ifdef DEBUG
		if (ep_stack_contents_get_length (stack_contents) == 0) {
			// This happens for pinvoke stubs on the top of the stack.
		}
		else {
			EP_ASSERT (!"Unexpected null ControlPC in stack walk callback");
		}
#endif
		// With FUNCTIONSONLY flag, we may hit frames without a meaningful control_pc, but with a valid MethodDesc.
		// There is no point in reporting those frames as ep_stack_contents_append doesn't actually record the function
		// in a Frame in release builds, it only records the control_pc.
		return SWA_CONTINUE;
	}

	EP_ASSERT (control_pc != 0);

	MethodDesc *method = frame->GetFunction ();
#ifdef FEATURE_MULTITHREADING
	if (ep_stack_contents_is_empty (stack_contents) &&
		(
#ifndef TARGET_WASMARCH
		 // The managed PollGC helper is not bound on Wasm.
		 method == CoreLibBinder::GetExistingMethod (METHOD__THREAD__POLLGC) ||
#endif // !TARGET_WASMARCH
		 method == CoreLibBinder::GetExistingMethod (METHOD__THREAD__POLLGC_WORKER))) {
		// Omit leading polling transitions, preserving the caller and the event.
		return SWA_CONTINUE;
	}
#endif // FEATURE_MULTITHREADING

	// Add the IP to the captured stack.
	ep_stack_contents_append (stack_contents, control_pc, method);

	// Continue the stack walk.
	return SWA_CONTINUE;
}

bool
ep_rt_coreclr_walk_managed_stack_for_thread (
	ep_rt_thread_handle_t thread,
	EventPipeStackContents *stack_contents)
{
	STATIC_CONTRACT_NOTHROW;
	EP_ASSERT (thread != NULL);
	EP_ASSERT (stack_contents != NULL);

	// Before we call into StackWalkFrames we need to mark GC_ON_TRANSITIONS as FALSE
	// because under GCStress runs (GCStress=0x3), a GC will be triggered for every transition,
	// which will cause the GC to try to walk the stack while we are in the middle of walking the stack.
	bool gc_on_transitions = GC_ON_TRANSITIONS (FALSE);

	StackWalkAction result = thread->StackWalkFrames (
		(PSTACKWALKFRAMESCALLBACK)stack_walk_callback,
		stack_contents,
		ALLOW_ASYNC_STACK_WALK | FUNCTIONSONLY | HANDLESKIPPEDFRAMES | ALLOW_INVALID_OBJECTS);

	GC_ON_TRANSITIONS (gc_on_transitions);
	return ((result == SWA_DONE) || (result == SWA_CONTINUE));
}

// The thread store lock must already be held by the thread before this function
// is called.  ThreadSuspend::SuspendEE acquires the thread store lock.
static
void
walk_managed_stack_for_threads (
	ep_rt_thread_handle_t sampling_thread,
	EventPipeEvent *sampling_event)
{
	STATIC_CONTRACT_NOTHROW;
	EP_ASSERT (sampling_thread != NULL);

	Thread *target_thread = NULL;

	EventPipeStackContents stack_contents;
	EventPipeStackContents *current_stack_contents;
	current_stack_contents = ep_stack_contents_init (&stack_contents);

	EP_ASSERT (current_stack_contents != NULL);

	// Iterate over all managed threads.
	// Assumes that the ThreadStoreLock is held because we've suspended all threads.
	while ((target_thread = ThreadStore::GetThreadList (target_thread)) != NULL) {
		ep_stack_contents_reset (current_stack_contents);

		// Walk the stack and write it out as an event.
		if (ep_rt_coreclr_walk_managed_stack_for_thread (target_thread, current_stack_contents) && !ep_stack_contents_is_empty (current_stack_contents)) {
			// Set the payload. If the thread is trapped for suspension, it was in cooperative mode (managed code).
			// Otherwise, it was in preemptive mode (external code).
			uint32_t payload_data = target_thread->HasThreadState (Thread::TS_SuspensionTrapped) ? EP_SAMPLE_PROFILER_SAMPLE_TYPE_MANAGED : EP_SAMPLE_PROFILER_SAMPLE_TYPE_EXTERNAL;

			// Write the sample.
			ep_write_sample_profile_event (
				sampling_thread,
				sampling_event,
				target_thread,
				current_stack_contents,
				(uint8_t *)&payload_data,
				sizeof (payload_data));
		}
	}

	ep_stack_contents_fini (current_stack_contents);
}

void
ep_rt_coreclr_sample_profiler_write_sampling_event_for_threads (
	ep_rt_thread_handle_t sampling_thread,
	EventPipeEvent *sampling_event)
{
	STATIC_CONTRACT_NOTHROW;
	EP_ASSERT (sampling_thread != NULL);

	// Check to see if we can suspend managed execution.
	if (ThreadSuspend::SysIsSuspendInProgress () || (ThreadSuspend::GetSuspensionThread () != 0))
		return;

	// Actually suspend managed execution.
	ThreadSuspend::SuspendEE (ThreadSuspend::SUSPEND_REASON::SUSPEND_OTHER);

	// Walk all managed threads and capture stacks.
	walk_managed_stack_for_threads (sampling_thread, sampling_event);

	// Resume managed execution.
	ThreadSuspend::RestartEE (true /* SuspendSucceeded */);

	return;
}

void
ep_rt_coreclr_session_stopping (void)
{
	STATIC_CONTRACT_NOTHROW;
#if defined(FEATURE_PGO) && defined(PERFTRACING_DISABLE_THREADS)
	// The EventPipe session_stopping helper has bound this thread to the stopping session as its rundown
	// session, so both the counter flush and capture-state events route only to that session.
	extern EventPipeEvent *EventPipeGetEventJitInstrumentationDataVerbose (void);
	EventPipeEvent *instrumentationEvent = EventPipeGetEventJitInstrumentationDataVerbose ();
	if (!ep_event_is_enabled_for_current_thread (instrumentationEvent))
		return;

	EX_TRY
	{
		PgoManager::LogInstrumentationData ();
	}
	EX_CATCH { }
	EX_END_CATCH

	EventPipeThread *thread = ep_thread_get ();
	EP_ASSERT (thread != nullptr);
	EventPipeSession *session = ep_thread_get_rundown_session (thread);
	EP_ASSERT (session != nullptr);
	uint64_t keywords;
	{
		CrstHolder lock (&_ep_rt_coreclr_config_lock);
		EventPipeSessionProvider *provider = ep_session_get_session_provider (session, ep_event_get_provider (instrumentationEvent));
		if (provider == nullptr)
			return;
		keywords = ep_session_provider_get_keywords (provider);
	}

	// Ordinary rundown runs after the runtime provider is disabled, so capture identities now.
	// TODO: Remove this pass when rundown can emit these identities (dotnet/runtime#139760).
	ETW::EnumerationLog::EnumerateForEventPipeCaptureState (keywords);
#endif // FEATURE_PGO && PERFTRACING_DISABLE_THREADS
}

#if defined(TARGET_WASI) && defined(PERFTRACING_DISABLE_THREADS)
// WASI has no host event loop to schedule EventPipe jobs (session streaming, diagnostic server) on,
// so they are kept on this list and run by the managed WasiEventLoop (WasiEventPipeJobs.cs).
// A job returns non-zero when it is done; otherwise it stays queued and runs again on the next pump.
// Single-threaded by construction, so no locking.
struct WasiEventPipeJob
{
	size_t (*Callback)(void *data);
	void *Data;
	WasiEventPipeJob *Next;
};

static WasiEventPipeJob *s_wasiJobsHead = nullptr;
static WasiEventPipeJob *s_wasiJobsTail = nullptr;

static void WasiAppendJob(WasiEventPipeJob *job)
{
	job->Next = nullptr;
	if (s_wasiJobsTail != nullptr)
		s_wasiJobsTail->Next = job;
	else
		s_wasiJobsHead = job;
	s_wasiJobsTail = job;
}

bool ep_rt_coreclr_wasi_queue_job (size_t (*cb)(void *data), void *data)
{
	_ASSERTE (cb != nullptr);
	WasiEventPipeJob *job = new (nothrow) WasiEventPipeJob();
	if (job == nullptr)
		return false;

	job->Callback = cb;
	job->Data = data;
	WasiAppendJob (job);
	return true;
}

bool ep_rt_coreclr_wasi_run_jobs (void)
{
	// Detach the current list so jobs queued while running are picked up on the next pump.
	WasiEventPipeJob *job = s_wasiJobsHead;
	s_wasiJobsHead = nullptr;
	s_wasiJobsTail = nullptr;

	while (job != nullptr)
	{
		WasiEventPipeJob *next = job->Next;
		if (job->Callback (job->Data) != 0)
			delete job;
		else
			WasiAppendJob (job);
		job = next;
	}

	return s_wasiJobsHead != nullptr;
}
#endif // TARGET_WASI && PERFTRACING_DISABLE_THREADS

#endif /* ENABLE_PERFTRACING */
