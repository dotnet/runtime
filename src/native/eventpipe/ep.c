#include "ep-rt-config.h"

#ifdef ENABLE_PERFTRACING
#if !defined(EP_INCLUDE_SOURCE_FILES) || defined(EP_FORCE_INCLUDE_SOURCE_FILES)

#define EP_IMPL_EP_GETTER_SETTER
#include "ep.h"
#include "ep-config.h"
#include "ep-config-internals.h"
#include "ep-buffer-manager.h"
#include "ep-event.h"
#include "ep-event-payload.h"
#include "ep-event-source.h"
#include "ep-provider.h"
#include "ep-provider-internals.h"
#include "ep-session.h"
#include "ep-sample-profiler.h"

//! This is CoreCLR specific keywords for native ETW events (ending up in event pipe).
//! The keywords below seems to correspond to:
//!  GCKeyword                          (0x00000001)
//!  LoaderKeyword                      (0x00000008)
//!  JitKeyword                         (0x00000010)
//!  NgenKeyword                        (0x00000020)
//!  unused_keyword                     (0x00000100)
//!  JittedMethodILToNativeMapKeyword   (0x00020000)
//!  ThreadTransferKeyword              (0x80000000)
uint64_t ep_default_rundown_keyword = 0x80020139;

static bool _ep_can_start_threads = false;
static dn_vector_t *_ep_deferred_disable_session_ids = NULL;

static EventPipeIpcStreamFactorySuspendedPortsCallback _ep_ipc_stream_factory_suspended_ports_callback = NULL;

static dn_vector_ptr_t *_ep_rundown_execution_checkpoints = NULL;

/*
 * Forward declares of all static functions.
 */

// _Requires_lock_held (ep)
static
bool
enabled (void);

// _Requires_lock_held (ep)
static
uint32_t
generate_session_index (void);

// _Requires_lock_held (ep)
static
bool
is_session_id_in_collection (EventPipeSessionID id);

// _Requires_lock_held (ep)
static
EventPipeSessionID
session_init (const EventPipeSessionOptions *options);

// _Requires_lock_held (ep)
static
void
session_fini (EventPipeSession *session);

static
void
log_process_info_event (EventPipeEventSource *event_source);

// _Requires_lock_held (ep)
static
void
enable_holding_lock (
	EventPipeSession *session,
	EventPipeProviderCallbackDataQueue *provider_callback_data_queue);

// _Requires_lock_held (ep)
static
void
disable_holding_lock (
	EventPipeSessionID id,
	EventPipeProviderCallbackDataQueue *provider_callback_data_queue);

static
void
capture_session_provider_state (EventPipeSessionID id);

static
void
stop_session (EventPipeSessionID id);

static
void
write_event (
	EventPipeEvent *ep_event,
	EventPipeEventPayload *payload,
	const uint8_t *activity_id,
	const uint8_t *related_activity_id);

static
void
write_event_2 (
	ep_rt_thread_handle_t thread,
	EventPipeEvent *ep_event,
	EventPipeEventPayload *payload,
	const uint8_t *activity_id,
	const uint8_t *related_activity_id,
	ep_rt_thread_handle_t event_thread,
	EventPipeStackContents *stack);

static
const ep_char8_t *
get_next_config_value (const ep_char8_t *data, const ep_char8_t **start, const ep_char8_t **end);

static
ep_char8_t *
get_next_config_value_as_utf8_string (const ep_char8_t **data);

static
uint64_t
get_next_config_value_as_uint64_t (const ep_char8_t **data);

static
uint32_t
get_next_config_value_as_uint32_t (const ep_char8_t **data);

static
void
enable_default_session_via_env_variables (void);

static
bool
session_requested_sampling (EventPipeSession *session);

static
bool
ipc_stream_factory_any_suspended_ports (void);

static
bool
check_options_valid (const EventPipeSessionOptions *options);

/*
 * Global volatile variables, only to be accessed through inlined volatile access functions.
 */

volatile EventPipeState _ep_state = EP_STATE_NOT_INITIALIZED;

volatile uint32_t _ep_number_of_sessions = 0;

volatile EventPipeSession *_ep_sessions [EP_MAX_NUMBER_OF_SESSIONS] = { 0 };

volatile uint64_t _ep_allow_write = 0;

/*
 * EventFilterDescriptor.
 */

EventFilterDescriptor *
ep_event_filter_desc_alloc (
	uint64_t ptr,
	uint32_t size,
	uint32_t type)
{
	EventFilterDescriptor *instance = ep_rt_object_alloc (EventFilterDescriptor);
	ep_raise_error_if_nok (instance != NULL);
	ep_raise_error_if_nok (ep_event_filter_desc_init (instance, ptr, size, type) != NULL);

ep_on_exit:
	return instance;

ep_on_error:
	ep_event_filter_desc_free (instance);
	instance = NULL;
	ep_exit_error_handler ();
}

EventFilterDescriptor *
ep_event_filter_desc_init (
	EventFilterDescriptor *event_filter_desc,
	uint64_t ptr,
	uint32_t size,
	uint32_t type)
{
	EP_ASSERT (event_filter_desc != NULL);

	event_filter_desc->ptr = ptr;
	event_filter_desc->size = size;
	event_filter_desc->type = type;

	return event_filter_desc;
}

void
ep_event_filter_desc_fini (EventFilterDescriptor * filter_desc)
{
	;
}

void
ep_event_filter_desc_free (EventFilterDescriptor * filter_desc)
{
	ep_return_void_if_nok (filter_desc != NULL);

	ep_event_filter_desc_fini (filter_desc);
	ep_rt_object_free (filter_desc);
}

/*
 * EventPipeProviderCallbackDataQueue.
 */

EventPipeProviderCallbackDataQueue *
ep_provider_callback_data_queue_init (EventPipeProviderCallbackDataQueue *provider_callback_data_queue)
{
	EP_ASSERT (provider_callback_data_queue != NULL);
	provider_callback_data_queue->queue = dn_queue_alloc ();
	return provider_callback_data_queue->queue ? provider_callback_data_queue : NULL;
}

void
ep_provider_callback_data_queue_fini (EventPipeProviderCallbackDataQueue *provider_callback_data_queue)
{
	ep_return_void_if_nok (provider_callback_data_queue != NULL);
	dn_queue_free (provider_callback_data_queue->queue);
	provider_callback_data_queue->queue = NULL;
}

/*
 * EventPipeProviderCallbackData.
 */

EventPipeProviderCallbackData *
ep_provider_callback_data_alloc (
	const ep_char8_t *filter_data,
	EventPipeCallback callback_function,
	void *callback_data,
	int64_t keywords,
	EventPipeEventLevel provider_level,
	bool enabled,
	EventPipeSessionID session_id,
	EventPipeProvider *provider)
{
	EventPipeProviderCallbackData *instance = ep_rt_object_alloc (EventPipeProviderCallbackData);
	ep_raise_error_if_nok (instance != NULL);

	ep_raise_error_if_nok (ep_provider_callback_data_init (
		instance,
		filter_data,
		callback_function,
		callback_data,
		keywords,
		provider_level,
		enabled,
		session_id,
		provider) != NULL);

ep_on_exit:
	return instance;

ep_on_error:
	ep_provider_callback_data_free (instance);
	instance = NULL;
	ep_exit_error_handler ();
}

EventPipeProviderCallbackData *
ep_provider_callback_data_alloc_copy (EventPipeProviderCallbackData *provider_callback_data_src)
{
	EventPipeProviderCallbackData *instance = ep_rt_object_alloc (EventPipeProviderCallbackData);
	ep_raise_error_if_nok (instance != NULL);

	if (provider_callback_data_src) {
		*instance = *provider_callback_data_src;
		instance->filter_data = ep_rt_utf8_string_dup (provider_callback_data_src->filter_data);
	}

ep_on_exit:
	return instance;

ep_on_error:
	ep_provider_callback_data_free (instance);
	instance = NULL;
	ep_exit_error_handler ();
}

EventPipeProviderCallbackData *
ep_provider_callback_data_alloc_move (EventPipeProviderCallbackData *provider_callback_data_src)
{
	EventPipeProviderCallbackData *instance = ep_rt_object_alloc (EventPipeProviderCallbackData);
	ep_raise_error_if_nok (instance != NULL);

	if (provider_callback_data_src) {
		*instance = *provider_callback_data_src;
		memset (provider_callback_data_src, 0, sizeof (*provider_callback_data_src));
	}

ep_on_exit:
	return instance;

ep_on_error:
	ep_provider_callback_data_free (instance);
	instance = NULL;
	ep_exit_error_handler ();
}

EventPipeProviderCallbackData *
ep_provider_callback_data_init (
	EventPipeProviderCallbackData *provider_callback_data,
	const ep_char8_t *filter_data,
	EventPipeCallback callback_function,
	void *callback_data,
	int64_t keywords,
	EventPipeEventLevel provider_level,
	bool enabled,
	EventPipeSessionID session_id,
	EventPipeProvider *provider)
{
	EP_ASSERT (provider_callback_data != NULL);

	provider_callback_data->filter_data = ep_rt_utf8_string_dup (filter_data);
	provider_callback_data->callback_function = callback_function;
	provider_callback_data->callback_data = callback_data;
	provider_callback_data->keywords = keywords;
	provider_callback_data->provider_level = provider_level;
	provider_callback_data->enabled = enabled;
	provider_callback_data->session_id = session_id;
	provider_callback_data->provider = provider;

	return provider_callback_data;
}

EventPipeProviderCallbackData *
ep_provider_callback_data_init_copy (
	EventPipeProviderCallbackData *provider_callback_data_dst,
	EventPipeProviderCallbackData *provider_callback_data_src)
{
	EP_ASSERT (provider_callback_data_dst != NULL);
	EP_ASSERT (provider_callback_data_src != NULL);

	*provider_callback_data_dst = *provider_callback_data_src;
	provider_callback_data_dst->filter_data = ep_rt_utf8_string_dup (provider_callback_data_src->filter_data);
	return provider_callback_data_dst;
}

EventPipeProviderCallbackData *
ep_provider_callback_data_init_move (
	EventPipeProviderCallbackData *provider_callback_data_dst,
	EventPipeProviderCallbackData *provider_callback_data_src)
{
	EP_ASSERT (provider_callback_data_dst != NULL);
	EP_ASSERT (provider_callback_data_src != NULL);

	*provider_callback_data_dst = *provider_callback_data_src;
	memset (provider_callback_data_src, 0, sizeof (*provider_callback_data_src));
	return provider_callback_data_dst;
}

void
ep_provider_callback_data_fini (EventPipeProviderCallbackData *provider_callback_data)
{
	ep_return_void_if_nok (provider_callback_data != NULL);
	ep_rt_utf8_string_free (provider_callback_data->filter_data);
}

void
ep_provider_callback_data_free (EventPipeProviderCallbackData *provider_callback_data)
{
	ep_return_void_if_nok (provider_callback_data != NULL);
	ep_provider_callback_data_fini (provider_callback_data);
	ep_rt_object_free (provider_callback_data);
}

void
eventpipe_collect_tracing_command_free_event_filter (EventPipeProviderEventFilter *event_filter)
{
	ep_return_void_if_nok (event_filter != NULL);

	ep_rt_object_array_free (event_filter->event_ids);

	ep_rt_object_free (event_filter);
}

void
eventpipe_collect_tracing_command_free_tracepoint_sets (EventPipeProviderTracepointSet *tracepoint_sets, uint32_t tracepoint_sets_len)
{
	ep_return_void_if_nok (tracepoint_sets != NULL);

	for (uint32_t i = 0; i < tracepoint_sets_len; ++i) {
		ep_rt_utf8_string_free (tracepoint_sets[i].tracepoint_name);
		ep_rt_object_array_free (tracepoint_sets[i].event_ids);
	}

	ep_rt_object_array_free (tracepoint_sets);
}

void
eventpipe_collect_tracing_command_free_tracepoint_config (EventPipeProviderTracepointConfiguration *tracepoint_config)
{
	ep_return_void_if_nok (tracepoint_config != NULL);

	ep_rt_utf8_string_free (tracepoint_config->default_tracepoint_name);

	eventpipe_collect_tracing_command_free_tracepoint_sets (tracepoint_config->non_default_tracepoints, tracepoint_config->non_default_tracepoints_length);

	ep_rt_object_free (tracepoint_config);
}

/*
 * EventPipeProviderConfiguration.
 */

EventPipeProviderConfiguration *
ep_provider_config_init (
	EventPipeProviderConfiguration *provider_config,
	const ep_char8_t *provider_name,
	uint64_t keywords,
	EventPipeEventLevel logging_level,
	const ep_char8_t *filter_data)
{
	EP_ASSERT (provider_config != NULL);
	EP_ASSERT (provider_name != NULL);

	provider_config->provider_name = ep_rt_utf8_string_dup (provider_name);
	provider_config->keywords = keywords;
	provider_config->logging_level = logging_level;
	provider_config->filter_data = NULL;
	if (filter_data != NULL)
		provider_config->filter_data = ep_rt_utf8_string_dup (filter_data);

	// Currently only supported through IPC Command
	provider_config->event_filter = NULL;
	provider_config->tracepoint_config = NULL;

	// Runtime specific rundown provider configuration.
	ep_rt_provider_config_init (provider_config);

	return provider_config;
}

void
ep_provider_config_fini (EventPipeProviderConfiguration *provider_config)
{
	ep_return_void_if_nok (provider_config != NULL);

	ep_rt_utf8_string_free (provider_config->provider_name);
	ep_rt_utf8_string_free (provider_config->filter_data);
	eventpipe_collect_tracing_command_free_event_filter (provider_config->event_filter);
	eventpipe_collect_tracing_command_free_tracepoint_config (provider_config->tracepoint_config);
}

/*
 * EventPipeExecutionCheckpoint.
 */

EventPipeExecutionCheckpoint *
ep_execution_checkpoint_alloc (
	const ep_char8_t *name,
	ep_timestamp_t timestamp)
{
	EventPipeExecutionCheckpoint *instance = ep_rt_object_alloc (EventPipeExecutionCheckpoint);
	ep_raise_error_if_nok (instance != NULL);

	instance->name = name ? ep_rt_utf8_string_dup (name) : NULL;
	instance->timestamp = timestamp;

ep_on_exit:
	return instance;

ep_on_error:
	ep_execution_checkpoint_free (instance);
	instance = NULL;
	ep_exit_error_handler ();
}

void
ep_execution_checkpoint_free (EventPipeExecutionCheckpoint *execution_checkpoint)
{
	ep_return_void_if_nok (execution_checkpoint != NULL);
	ep_rt_object_free (execution_checkpoint);
}

/*
 * EventPipe.
 */

static
bool
enabled (void)
{
	ep_requires_lock_held ();
	return (ep_volatile_load_eventpipe_state_without_barrier () >= EP_STATE_INITIALIZED &&
			ep_volatile_load_number_of_sessions_without_barrier () > 0);
}

static
uint32_t
generate_session_index (void)
{
	ep_requires_lock_held ();

	for (uint32_t i = 0; i < EP_MAX_NUMBER_OF_SESSIONS; ++i)
		if (ep_volatile_load_session_without_barrier (i) == NULL)
			return i;
	return EP_MAX_NUMBER_OF_SESSIONS;
}

static
bool
is_session_id_in_collection (EventPipeSessionID session_id)
{
	EP_ASSERT (session_id != 0);

	ep_requires_lock_held ();

	const EventPipeSession *const session = (EventPipeSession *)(uintptr_t)session_id;
	for (uint32_t i = 0; i < EP_MAX_NUMBER_OF_SESSIONS; ++i) {
		if (ep_volatile_load_session (i) == session) {
			EP_ASSERT (i == ep_session_get_index (session));
			return true;
		}
	}

	return false;
}

static bool check_options_valid (const EventPipeSessionOptions *options)
{
	if (options->format >= EP_SERIALIZATION_FORMAT_COUNT)
		return false;
	if (options->circular_buffer_size_in_mb <= 0 && ep_session_type_uses_buffer_manager (options->session_type))
		return false;
	if (options->providers == NULL || options->providers_len <= 0)
		return false;
	if ((options->session_type == EP_SESSION_TYPE_FILE || options->session_type == EP_SESSION_TYPE_FILESTREAM) && options->output_path == NULL)
		return false;
	if (options->session_type == EP_SESSION_TYPE_IPCSTREAM && options->stream == NULL)
		return false;
	// More UserEvents specific checks can be added here.
	if (options->session_type == EP_SESSION_TYPE_USEREVENTS && options->user_events_data_fd == -1)
		return false;

	return true;
}

// Allocates and publishes a new EventPipe session, but leaves it INERT: reachable in the session array, yet its
// providers are unconfigured, its allow_write bit is clear, and number_of_sessions is not bumped - so it captures
// nothing and is invisible to provider config. Configuring providers, dispatching the provider-enable callbacks,
// and starting the drain thread happen in the separate streaming-start phase the caller must run next.
static
EventPipeSessionID
session_init (const EventPipeSessionOptions *options)
{
	ep_requires_lock_held ();

	EP_ASSERT (options != NULL);
	EP_ASSERT (options->format < EP_SERIALIZATION_FORMAT_COUNT);
	EP_ASSERT (!ep_session_type_uses_buffer_manager (options->session_type) || options->circular_buffer_size_in_mb > 0);
	EP_ASSERT (options->providers_len > 0 && options->providers != NULL);

	EventPipeSession *session = NULL;
	EventPipeSessionID session_id = 0;
	uint32_t session_index = 0;

	ep_raise_error_if_nok (ep_volatile_load_eventpipe_state () == EP_STATE_INITIALIZED);

	session_index = generate_session_index ();
	ep_raise_error_if_nok (session_index < EP_MAX_NUMBER_OF_SESSIONS);

	session = ep_session_alloc (
		session_index,
		options->output_path,
		options->stream,
		options->session_type,
		options->format,
		options->rundown_keyword,
		options->stackwalk_requested,
		options->circular_buffer_size_in_mb,
		options->providers,
		options->providers_len,
		options->sync_callback,
		options->callback_additional_data,
		options->user_events_data_fd,
		options->buffering_mode);

	ep_raise_error_if_nok (session != NULL && ep_session_is_valid (session));

	session_id = (EventPipeSessionID)session;

	// Return if the index is invalid.
	if (ep_session_get_index (session) >= EP_MAX_NUMBER_OF_SESSIONS) {
		EP_ASSERT (!"Session index was out of range.");
		ep_raise_error ();
	}

	if (ep_volatile_load_number_of_sessions () >= EP_MAX_NUMBER_OF_SESSIONS) {
		EP_ASSERT (!"max number of sessions reached.");
		ep_raise_error ();
	}

	// Enable the EventPipe EventSource.
	ep_raise_error_if_nok (ep_event_source_enable (ep_event_source_get (), session));

	// Save the session.
	if (ep_volatile_load_session_without_barrier (ep_session_get_index (session)) != NULL) {
		EP_ASSERT (!"Attempting to override an existing session.");
		ep_raise_error ();
	}

	// Publish the session but leave it inert: providers are not configured, no callbacks are generated, and
	// allow_write / number_of_sessions stay untouched until the enable phase runs. The config session-walks skip
	// sessions whose allow_write bit is clear, and producers skip them too, so an inert session is invisible.
	ep_volatile_store_session (ep_session_get_index (session), session);

ep_on_exit:
	ep_requires_lock_held ();
	return session_id;

ep_on_error:
	ep_session_dec_ref (session);
	session_id = 0;
	ep_exit_error_handler ();
}

// Mirror of session init: unpublishes the session from the array and reclaims it. Runs under the lock. Always
// runs, since even an inert session was allocated and published, so session_init immediately followed by
// session_fini never leaks the slot. The enable-undo and drain live in disable_holding_lock; by the time an
// enabled session reaches here it has already been unpublished and drained there.
static
void
session_fini (EventPipeSession *session)
{
	ep_requires_lock_held ();

	// Unpublish: an inert session is still published here; an enabled session was already unpublished by
	// disable_holding_lock before it drained, so storing NULL again is harmless. Either way the slot ends up NULL.
	ep_volatile_store_session (ep_session_get_index (session), NULL);

	// Destroy: close releases the buffers and detaches per-thread states so a session that later reuses this
	// slot index is never mistaken for this one; dropping the reference frees at the last ref.
	ep_session_close (session);

	ep_session_dec_ref (session);

	ep_requires_lock_held ();
}

// Sends the one-shot process-information event (the managed command line) into the session. Used only by the
// teardown path below, which logs it before the providers are turned off.
static
void
log_process_info_event (EventPipeEventSource *event_source)
{
	// Get the managed command line.
	const ep_char8_t *cmd_line = ep_rt_diagnostics_command_line_get ();

	// Log the process information event.
	ep_event_source_send_process_info (event_source, cmd_line);
}

// The "enable" half of session startup, run under the lock once the session has been published inert: configures
// providers, sets allow_write, bumps number_of_sessions, and inits/enables the sample profiler, collecting the
// provider-enable callbacks onto the queue for the caller to dispatch after the drain thread is running.
static
void
enable_holding_lock (
	EventPipeSession *session,
	EventPipeProviderCallbackDataQueue *provider_callback_data_queue)
{
	ep_requires_lock_held ();

	EP_ASSERT (session != NULL);

	// Register the SampleProfiler the very first time (if supported).
	ep_sample_profiler_init (provider_callback_data_queue);

	// Mark the session writable before configuring providers so config_enable_disable's session walk
	// includes it (see the allow_write gate in config_compute_keyword_and_level / config_register_provider).
	ep_volatile_store_allow_write (ep_volatile_load_allow_write () | ep_session_get_mask (session));
	ep_volatile_store_number_of_sessions (ep_volatile_load_number_of_sessions () + 1);

	// Enable tracing. Provider-enable callbacks are collected onto the queue and dispatched by the caller once the
	// drain thread is running - not fired inline here.
	config_enable_disable (ep_config_get (), session, provider_callback_data_queue, true);

	if (session_requested_sampling (session))
		ep_sample_profiler_enable ();

	ep_requires_lock_held ();
}

// Tears a session down and reclaims it - the counterpart to session creation plus enable. Runs under the lock,
// in two steps: undo enable (only if the session was enabled), then session fini to unpublish, drain, and free.
//   1. Undo enable (only if enabled): stop new activity - abort Block writers, disable the profiler and
//      providers, run rundown, clear allow_write. Reverses the enable phase.
//   2. session fini (always): unpublish, drain the enabled session's buffers, then close and free. Mirror of
//      session creation.
// The "only if enabled" guard exists because publish and enable run under separate lock acquisitions, so a
// disable can observe a published-but-inert session (e.g. shutdown racing an in-progress enable). An inert
// session has nothing configured, counted, buffered, or started, so step 1 is skipped and session fini just
// unpublishes and frees.
static
void
disable_holding_lock (
	EventPipeSessionID id,
	EventPipeProviderCallbackDataQueue *provider_callback_data_queue)
{
	EP_ASSERT (id != 0);

	ep_requires_lock_held ();

	if (is_session_id_in_collection (id)) {
		EventPipeSession *const session = (EventPipeSession *)(uintptr_t)id;

		// Phase 1 - undo enable. An enabled session has its allow_write bit set; a published-but-still-inert
		// one (session_init done, not yet started) does not, and skips straight to reclaim in session_fini.
		if ((ep_volatile_load_allow_write () & ep_session_get_mask (session)) != 0) {
			EventPipeBufferManager *const buffer_manager = ep_session_get_buffer_manager (session);
			if (buffer_manager != NULL)
				ep_buffer_manager_abort_blocked_writers (buffer_manager);

			if (session_requested_sampling (session)) {
				// Disable the profiler.
				ep_sample_profiler_disable ();
			}

			// Log the process information event.
			log_process_info_event (ep_event_source_get ());

			// Disable session tracing.
			config_enable_disable (ep_config_get (), session, provider_callback_data_queue, false);

			ep_session_disable (session); // WriteAllBuffersToFile, disable user_events, and remove providers.

			// Do rundown before fully stopping the session unless rundown wasn't requested
			if ((ep_session_get_rundown_keyword (session) != 0) && _ep_can_start_threads) {
				ep_session_enable_rundown (session); // Set Rundown provider.
				EventPipeThread *const thread = ep_thread_get_or_create ();
				if (thread != NULL) {
					ep_thread_set_as_rundown_thread (thread, session);
					{
						config_enable_disable (ep_config_get (), session, provider_callback_data_queue, true);
						{
							ep_session_execute_rundown (session, _ep_rundown_execution_checkpoints);
						}
						config_enable_disable(ep_config_get (), session, provider_callback_data_queue, false);
					}
					ep_thread_set_as_rundown_thread (thread, NULL);
				} else {
					EP_ASSERT (!"Failed to get or create the EventPipeThread for rundown events.");
				}
			}

			ep_volatile_store_allow_write (ep_volatile_load_allow_write () & ~(ep_session_get_mask (session)));

			// Unpublish before draining so no new events land mid-flush, then wait out in-flight writers,
			// flush the buffers, uncount, and write the final sequence point. An inert session skips all of
			// this; its unpublish happens in session_fini below.
			EP_ASSERT (ep_volatile_load_session (ep_session_get_index (session)) == session);
			ep_volatile_store_session (ep_session_get_index (session), NULL);

			ep_session_wait_for_inflight_thread_ops (session);

			bool ignored;
			ep_session_write_all_buffers_to_file (session, true, &ignored);

			ep_volatile_store_number_of_sessions (ep_volatile_load_number_of_sessions () - 1);

			// Write a final sequence point to the file now that all events have been emitted.
			ep_session_write_sequence_point_unbuffered (session);
		}

		// Phase 2 - unpublish (if still published) and reclaim the object (mirror of session creation).
		session_fini (session);

		// Providers can't be deleted during tracing because they may be needed when serializing the file.
		// Allow delete deferred providers to accumulate to mitigate potential use-after-free should
		// another EventPipe session hold a reference to a provider set for deferred deletion.
		// config_delete_deferred_providers(ep_config_get ());
	}

	ep_requires_lock_held ();
	return;
}

bool
ep_event_is_enabled_for_current_thread (EventPipeEvent *ep_event)
{
	EP_ASSERT (ep_event != NULL);

	// A thread scoped to a single session (rundown, or an end-of-session flush) consults only that session's
	// mask, so the caller emits exactly what routes to it; otherwise fall back to global enablement.
	EventPipeThread *thread = ep_thread_get ();
	if (thread != NULL) {
		EventPipeSession *rundown_session = ep_thread_get_rundown_session (thread);
		if (rundown_session != NULL)
			return ep_event_is_enabled_by_mask (ep_event, ep_session_get_mask (rundown_session));
	}

	return ep_event_is_enabled (ep_event);
}

static
void
session_stopping (EventPipeSessionID id)
{
	capture_session_provider_state (id);

#ifdef PERFTRACING_DISABLE_THREADS
	// Give the runtime a chance to emit end-of-session data (e.g. block-count PGO) into the stopping session
	// before it is disabled. Bind the current thread to that session as its rundown session so the runtime's
	// emitted events route only to it (see ep_event_is_enabled_for_current_thread and the rundown path in
	// write_event_2), invoke the hook, then restore the previous binding. Runs before the disable lock because
	// emitting events re-enters the write path, which must not run with the lock held.
	EventPipeThread *thread = ep_thread_get_or_create ();
	if (thread == NULL)
		return;

	EventPipeSession *prev_rundown_session = NULL;
	bool bound = false;

	EP_LOCK_ENTER (section1)
		if (is_session_id_in_collection (id)) {
			prev_rundown_session = ep_thread_get_rundown_session (thread);
			ep_thread_set_as_rundown_thread (thread, (EventPipeSession *)(uintptr_t)id);
			bound = true;
		}
	EP_LOCK_EXIT (section1)

	if (bound) {
		ep_rt_session_stopping ();

		EP_LOCK_ENTER (section2)
			ep_thread_set_as_rundown_thread (thread, prev_rundown_session);
			bound = false;
		EP_LOCK_EXIT (section2)
	}

ep_on_exit:
	return;

ep_on_error:
	// The restore lock could not be acquired; unbind anyway rather than leave the thread scoped to a session.
	if (bound)
		ep_thread_set_as_rundown_thread (thread, prev_rundown_session);
	ep_exit_error_handler ();
#endif
}

static
void
capture_session_provider_state (EventPipeSessionID id)
{
	// Capture-state maps to SendManifest for managed providers. Only notify providers whose handler
	// explicitly supports flushing; this is not a general capture-state notification.
	static const ep_char8_t *const provider_names [] = {
		"System.Runtime.CompilerServices.AsyncProfilerEventSource"
	};

	EventPipeThread *thread = ep_thread_get_or_create ();
	if (thread == NULL || ep_thread_get_capturing_provider_state (thread))
		return;

	ep_thread_set_capturing_provider_state (thread, true);
	for (uint32_t i = 0; i < sizeof (provider_names) / sizeof (provider_names [0]); ++i) {
		EventPipeProviderCallbackData callback_data;
		bool prepared = false;

		EP_LOCK_ENTER (section1)
			if (is_session_id_in_collection (id)) {
				EventPipeSession *session = (EventPipeSession *)(uintptr_t)id;
				uint64_t session_mask = ep_session_get_mask (session);
				EventPipeProvider *provider = config_get_provider (ep_config_get (), provider_names [i]);
				if ((ep_volatile_load_allow_write () & session_mask) != 0 &&
					provider != NULL && ep_provider_is_enabled_by_mask (provider, session_mask)) {
					// Release producers before waiting for a provider's own flush lock.
					EventPipeBufferManager *buffer_manager = ep_session_get_buffer_manager (session);
					if (buffer_manager != NULL)
						ep_buffer_manager_abort_blocked_writers (buffer_manager);
					provider_prepare_capture_state_callback (provider, &callback_data, id);
					prepared = true;
				}
			}
		EP_LOCK_EXIT (section1)

		if (prepared) {
			// Do not bind a rundown session: shared provider buffers belong to all matching sessions.
			ep_rt_prepare_provider_invoke_callback (&callback_data);
			provider_invoke_capture_state_callback (&callback_data);
			ep_provider_callback_data_fini (&callback_data);
		}
	}

ep_on_exit:
	ep_thread_set_capturing_provider_state (thread, false);
	return;

ep_on_error:
	ep_exit_error_handler ();
}

// Disable driver, entered without the lock from ep_disable and the deferred-disable replay in ep_finish_init:
// take the lock and run the teardown, then dispatch the balanced provider-disable callbacks outside the lock.
// This is the disable-side counterpart to the enable driver, which does the same take-lock / enable / dispatch
// shape for startup.
static
void
stop_session (EventPipeSessionID id)
{
	ep_requires_lock_not_held ();

	if (_ep_can_start_threads)
		ep_rt_thread_setup ();

	if (id == 0)
		return;

	// Don't block GC during clean-up.
	EP_GCX_PREEMP_ENTER

		session_stopping (id);

		EventPipeProviderCallbackDataQueue callback_data_queue;
		EventPipeProviderCallbackData provider_callback_data;
		EventPipeProviderCallbackDataQueue *provider_callback_data_queue = ep_provider_callback_data_queue_init (&callback_data_queue);

		EP_LOCK_ENTER (section2)
			if (is_session_id_in_collection (id))
				disable_holding_lock (id, provider_callback_data_queue);
		EP_LOCK_EXIT (section2)

		while (ep_provider_callback_data_queue_try_dequeue (provider_callback_data_queue, &provider_callback_data)) {
			ep_rt_prepare_provider_invoke_callback (&provider_callback_data);
			provider_invoke_callback (&provider_callback_data);
			ep_provider_callback_data_fini (&provider_callback_data);
		}

		ep_provider_callback_data_queue_fini (provider_callback_data_queue);

#ifdef EP_CHECKED_BUILD
		EP_LOCK_ENTER (section3)
			if (ep_volatile_load_number_of_sessions () == 0 && ep_volatile_load_eventpipe_state () != EP_STATE_SHUTTING_DOWN) {
				// Providers refresh their cached state from inside their callbacks, so it is only final once no callbacks are pending.
				bool callbacks_pending = false;
				DN_LIST_FOREACH_BEGIN (EventPipeProvider *, provider, ep_config_get ()->provider_list) {
					if (provider->callbacks_pending != 0) {
						callbacks_pending = true;
						break;
					}
				} DN_LIST_FOREACH_END;
				if (!callbacks_pending)
					EP_ASSERT (ep_rt_providers_validate_all_disabled ());
			}
		EP_LOCK_EXIT (section3)
#endif

	EP_GCX_PREEMP_EXIT

ep_on_exit:
	ep_requires_lock_not_held ();
	return;

ep_on_error:
	ep_exit_error_handler ();
}

static
void
write_event (
	EventPipeEvent *ep_event,
	EventPipeEventPayload *payload,
	const uint8_t *activity_id,
	const uint8_t *related_activity_id)
{
	EP_ASSERT (ep_event != NULL);
	EP_ASSERT (payload != NULL);

	// We can't proceed if tracing is not initialized.
	ep_return_void_if_nok (ep_volatile_load_eventpipe_state () >= EP_STATE_INITIALIZED);

	// Exit early if the event is not enabled.
	ep_return_void_if_nok (ep_event_is_enabled (ep_event));

	// Get current thread.
	ep_rt_thread_handle_t thread = ep_rt_thread_get_handle ();

	// If the activity id isn't specified AND we are in a eventpipe thread, pull it from the current thread.
	// If pThread is NULL (we aren't in writing from a managed thread) then activity_id can be NULL
	if (activity_id == NULL && thread != NULL)
		activity_id = ep_thread_get_activity_id_cref (ep_thread_get_activity_id_handle ());

	write_event_2 (
		thread,
		ep_event,
		payload,
		activity_id,
		related_activity_id,
		NULL,
		NULL);
}

static
void
write_event_2 (
	ep_rt_thread_handle_t thread,
	EventPipeEvent *ep_event,
	EventPipeEventPayload *payload,
	const uint8_t *activity_id,
	const uint8_t *related_activity_id,
	ep_rt_thread_handle_t event_thread,
	EventPipeStackContents *stack)
{
	EP_ASSERT (ep_event != NULL);
	EP_ASSERT (payload != NULL);

	// We can't proceed if tracing is not initialized.
	ep_return_void_if_nok (ep_volatile_load_eventpipe_state () >= EP_STATE_INITIALIZED);

	EventPipeThread *const current_thread = ep_thread_get_or_create ();
	if (!current_thread) {
		EP_ASSERT (!"Failed to get or create an EventPipeThread.");
		return;
	}

	if (ep_thread_is_rundown_thread (current_thread)) {
		EventPipeSession *const rundown_session = ep_thread_get_rundown_session (current_thread);
		EP_ASSERT (rundown_session != NULL);
		EP_ASSERT (thread != NULL);

		ep_thread_set_session_use_in_progress (current_thread, ep_session_get_index (rundown_session) | EP_SESSION_USE_WRITE_BUFFER_IN_USE);
		uint8_t *data = ep_event_payload_get_flat_data (payload);
		if (thread != NULL && rundown_session != NULL && data != NULL) {
			// Rundown runs on the disabling thread during teardown; blocking it for buffer capacity would
			// stall the very shutdown that drains and frees those buffers, so rundown never blocks.
			ep_session_write_event (
				rundown_session,
				thread,
				ep_event,
				payload,
				activity_id,
				related_activity_id,
				event_thread,
				stack);
		}
		ep_thread_set_session_use_in_progress (current_thread, UINT32_MAX);
	} else {
		for (uint32_t i = 0; i < EP_MAX_NUMBER_OF_SESSIONS; ++i) {
			if ((ep_volatile_load_allow_write () & ((uint64_t)1 << i)) == 0)
				continue;

			// Now that we know this session is probably live we pay the perf cost of the memory barriers
			// Setting this flag lets a thread trying to do a concurrent disable that it is not safe to delete
			// session ID i. The if check above also ensures that once the session is unpublished this thread
			// will eventually stop ever storing ID i into the session_use_in_progress flag. This is important to
			// guarantee termination of the YIELD_WHILE loop in ep_session_wait_for_inflight_thread_ops.
			// Set WRITE_BUFFER_IN_USE so the reader waits for us before stealing the buffer.
			ep_thread_set_session_use_in_progress (current_thread, i | EP_SESSION_USE_WRITE_BUFFER_IN_USE);
			{
				// Disable is allowed to set s_pSessions[i] = NULL at any time, and that may have occurred
				// between the allow-write check and this load; re-loading on each block-mode retry below
				// also picks up such an unpublish. The first write and every block-mode retry share the
				// single ep_session_write_event call in this loop.
				EventPipeSession *write_session = ep_volatile_load_session (i);
				EventPipeWriteEventResult write_result = EP_WRITE_EVENT_RESULT_NOT_WRITTEN;
				EventPipeBufferManager *buffer_manager = NULL;
				while (write_session != NULL) {
					write_result = ep_session_write_event (
						write_session,
						thread,
						ep_event,
						payload,
						activity_id,
						related_activity_id,
						event_thread,
						stack);
					if (write_result != EP_WRITE_EVENT_RESULT_BLOCKED)
						break;

					// Block (non-lossy) mode: buffers full but the session is live, so park and retry instead
					// of dropping. While parked we clear WRITE_BUFFER_IN_USE (keeping the index) so the reader
					// can drain our full buffer; the retained index pins the buffer manager so teardown waits
					// us out. We then re-publish the bit and re-load the session (disable may have unpublished
					// it) before looping back to retry. If teardown aborts while parked, or the session is
					// disabled out from under us, we drop the event.
					if (buffer_manager == NULL)
						buffer_manager = ep_session_get_buffer_manager (write_session);

					// Park: drop the write-buffer bit so the reader can drain our buffer, then wait. The fair
					// reserve inside ep_session_write_event enqueued us, so we park on our own event until the
					// reader (or teardown) wakes us.
					ep_thread_set_session_use_in_progress (current_thread, i);
					if (ep_buffer_manager_is_aborting (buffer_manager))
						break; // teardown: give up and drop the event
					ep_buffer_manager_writer_wait_for_capacity (buffer_manager, current_thread);
					if (ep_buffer_manager_is_aborting (buffer_manager))
						break; // teardown: give up and drop the event

					// Retry: re-publish the write-buffer bit and re-load the session before looping.
					ep_thread_set_session_use_in_progress (current_thread, i | EP_SESSION_USE_WRITE_BUFFER_IN_USE);
					write_session = ep_volatile_load_session (i);
				}
				// If we gave up on a BLOCKED event during teardown (the session started aborting), it will never
				// be written. Account it as a drop by bumping the thread's sequence number so it stays visible to
				// sequence-number based drop detection, matching the buffer manager's terminal drop paths.
				if (write_result == EP_WRITE_EVENT_RESULT_BLOCKED && write_session != NULL) {
					EventPipeThreadSessionState *blocked_session_state = ep_thread_get_volatile_session_state (current_thread, write_session);
					if (blocked_session_state != NULL)
						ep_thread_session_state_increment_sequence_number (blocked_session_state);
				}
			}
			// Do not reference session past this point; we are signaling the teardown path that it is safe to
			// delete it.
			ep_thread_set_session_use_in_progress (current_thread, UINT32_MAX);
		}
	}
}

static
const ep_char8_t *
get_next_config_value (const ep_char8_t *data, const ep_char8_t **start, const ep_char8_t **end)
{
	EP_ASSERT (data != NULL);
	EP_ASSERT (start != NULL);
	EP_ASSERT (end != NULL);

	*start = data;
	while (*data != '\0' && *data != ',' && *data != ':')
		data++;

	*end = data;

	if (*data == '\0')
		return NULL;
	else if (*data == ',')
		return data;
	else
		return ++data;
}

static
ep_char8_t *
get_next_config_value_as_utf8_string (const ep_char8_t **data)
{
	EP_ASSERT (data != NULL);

	ep_char8_t *buffer = NULL;

	const ep_char8_t *start = NULL;
	const ep_char8_t *end = NULL;
	*data = get_next_config_value (*data, &start, &end);

	ptrdiff_t byte_len = end - start;
	if (byte_len != 0)
		buffer = ep_rt_utf8_string_dup_range(start, end);

	return buffer;
}

static
uint64_t
get_next_config_value_as_uint64_t (const ep_char8_t **data)
{
	EP_ASSERT (data != NULL);

	ep_char8_t *value_as_utf8 = get_next_config_value_as_utf8_string (data);

	uint64_t value = UINT64_MAX;
	if (value_as_utf8) {
		value = (uint64_t)strtoull (value_as_utf8, NULL, 16);
		ep_rt_utf8_string_free (value_as_utf8);
	}
	return value;
}

static
uint32_t
get_next_config_value_as_uint32_t (const ep_char8_t **data)
{
	EP_ASSERT (data != NULL);

	ep_char8_t *value_as_utf8 = get_next_config_value_as_utf8_string (data);

	uint32_t value = UINT32_MAX;
	if (value_as_utf8) {
		value = (uint32_t)strtoul (value_as_utf8, NULL, 10);
		ep_rt_utf8_string_free (value_as_utf8);
	}
	return value;
}

//
// If EventPipe environment variables are specified, parse them and start a session.
//
static
void
enable_default_session_via_env_variables (void)
{
	ep_char8_t *ep_config = NULL;
	ep_char8_t *ep_config_output_path = NULL;
	uint32_t ep_circular_mb = 0;
	const ep_char8_t *output_path = NULL;

	if (ep_rt_config_value_get_enable ()) {
		ep_config = ep_rt_config_value_get_config ();
		ep_config_output_path = ep_rt_config_value_get_output_path ();

		ep_char8_t pidStr[24];
		ep_rt_utf8_string_snprintf(pidStr, ARRAY_SIZE (pidStr), "%u", (unsigned)ep_rt_current_process_get_id());

		while (true)
		{
			if (ep_rt_utf8_string_replace(&ep_config_output_path, "{pid}", pidStr))
			{
				// In case there is a second use of {pid} in the output path
				continue;
			}

			// No more instances of {pid} in the OutputPath
			break;
		}

		ep_circular_mb = ep_rt_config_value_get_circular_mb ();
		output_path = NULL;

		output_path = ep_config_output_path ? ep_config_output_path : "trace.nettrace";
		ep_circular_mb = ep_circular_mb > 0 ? ep_circular_mb : 1;

		uint32_t buffering_mode = ep_rt_config_value_get_buffering_mode ();
		if (buffering_mode == EP_BUFFERING_MODE_DROP || buffering_mode == EP_BUFFERING_MODE_BLOCK) {
			uint64_t session_id = ep_init_session_2 (
				output_path,
				ep_circular_mb,
				ep_config,
				ep_rt_config_value_get_output_streaming () ? EP_SESSION_TYPE_FILESTREAM : EP_SESSION_TYPE_FILE,
				EP_SERIALIZATION_FORMAT_NETTRACE_V4,
				ep_default_rundown_keyword,
				NULL,
				NULL,
				NULL,
				(EventPipeBufferingMode)buffering_mode);

			if (session_id)
				ep_start_session (session_id);
		}
	}

	ep_rt_utf8_string_free (ep_config_output_path);
	ep_rt_utf8_string_free (ep_config);
	return;
}

static
bool
session_requested_sampling (EventPipeSession *session)
{
	EP_ASSERT (session != NULL);
	return ep_session_provider_list_find_by_name (ep_session_provider_list_get_providers (ep_session_get_providers (session)), ep_config_get_sample_profiler_provider_name_utf8 ()) != NULL;
}

static
bool
ipc_stream_factory_any_suspended_ports (void)
{
	return _ep_ipc_stream_factory_suspended_ports_callback ? _ep_ipc_stream_factory_suspended_ports_callback () : false;
}

#ifdef EP_CHECKED_BUILD
void
ep_requires_lock_held (void)
{
	ep_rt_config_requires_lock_held ();
}

void
ep_requires_lock_not_held (void)
{
	ep_rt_config_requires_lock_not_held ();
}
#endif

EventPipeSessionID
ep_init_session (
	const ep_char8_t *output_path,
	uint32_t circular_buffer_size_in_mb,
	const EventPipeProviderConfiguration *providers,
	uint32_t providers_len,
	EventPipeSessionType session_type,
	EventPipeSerializationFormat format,
	uint64_t rundown_keyword,
	IpcStream *stream,
	EventPipeSessionSynchronousCallback sync_callback,
	void *callback_additional_data)
{
	EventPipeSessionID sessionId = 0;

	EventPipeSessionOptions options;
	ep_session_options_init (
		&options,
		output_path,
		circular_buffer_size_in_mb,
		providers,
		providers_len,
		session_type,
		format,
		rundown_keyword,
		true, // stackwalk_requested
		stream,
		sync_callback,
		callback_additional_data,
		0,
		EP_BUFFERING_MODE_DROP);

	sessionId = ep_init_session_3 (&options);

	ep_session_options_fini (&options);

	return sessionId;
}

EventPipeSessionID
ep_init_session_2 (
	const ep_char8_t *output_path,
	uint32_t circular_buffer_size_in_mb,
	const ep_char8_t *providers_config,
	EventPipeSessionType session_type,
	EventPipeSerializationFormat format,
	uint64_t rundown_keyword,
	IpcStream *stream,
	EventPipeSessionSynchronousCallback sync_callback,
	void *callback_additional_data,
	EventPipeBufferingMode buffering_mode)
{
	const ep_char8_t *providers_config_to_parse = providers_config;
	int32_t providers_len = 0;
	EventPipeProviderConfiguration *providers = NULL;
	int32_t current_provider = 0;
	uint64_t session_id = 0;
	EventPipeSessionOptions options;

	// If no specific providers config is used, enable EventPipe session
	// with the default provider configurations.
	if (!providers_config_to_parse || *providers_config_to_parse == '\0') {
		providers_len = 3;

		providers = ep_rt_object_array_alloc (EventPipeProviderConfiguration, providers_len);
		ep_raise_error_if_nok (providers != NULL);

		ep_provider_config_init (&providers [0], ep_config_get_public_provider_name_utf8 (), 0x4c14fccbd, EP_EVENT_LEVEL_VERBOSE, NULL);
		ep_provider_config_init (&providers [1], ep_config_get_private_provider_name_utf8 (), 0x4002000b, EP_EVENT_LEVEL_VERBOSE, NULL);
		ep_provider_config_init (&providers [2], ep_config_get_sample_profiler_provider_name_utf8 (), 0x0, EP_EVENT_LEVEL_VERBOSE, NULL);
	} else {
		// Count number of providers to parse.
		while (*providers_config_to_parse != '\0') {
			providers_len += 1;
			while (*providers_config_to_parse != '\0' && *providers_config_to_parse != ',')
				providers_config_to_parse++;

			if (*providers_config_to_parse != '\0')
				providers_config_to_parse++;
		}

		providers_config_to_parse = providers_config;

		providers = ep_rt_object_array_alloc (EventPipeProviderConfiguration, providers_len);
		ep_raise_error_if_nok (providers != NULL);

		while (*providers_config_to_parse != '\0') {
			ep_char8_t *provider_name = NULL;
			uint64_t keyword_mask = 0;
			EventPipeEventLevel level = EP_EVENT_LEVEL_VERBOSE;
			ep_char8_t *args = NULL;

			if (providers_config_to_parse && *providers_config_to_parse != ',') {
				provider_name = get_next_config_value_as_utf8_string (&providers_config_to_parse);
				ep_raise_error_if_nok (provider_name != NULL);
			}

			if (providers_config_to_parse && *providers_config_to_parse != ',')
				keyword_mask = get_next_config_value_as_uint64_t (&providers_config_to_parse);

			if (providers_config_to_parse && *providers_config_to_parse != ',')
				level = (EventPipeEventLevel)get_next_config_value_as_uint32_t (&providers_config_to_parse);

			if (providers_config_to_parse && *providers_config_to_parse != ',')
				args = get_next_config_value_as_utf8_string (&providers_config_to_parse);

			ep_provider_config_init (&providers [current_provider++], provider_name, keyword_mask, level, args);
			ep_rt_utf8_string_free (provider_name);
			ep_rt_utf8_string_free (args);

			if (!providers_config_to_parse)
				break;

			while (*providers_config_to_parse != '\0' && *providers_config_to_parse != ',')
				providers_config_to_parse++;

			if (*providers_config_to_parse != '\0')
				providers_config_to_parse++;
		}
	}

	// Build options directly instead of calling ep_init_session, which always defaults to Drop, so the requested
	// buffering mode is carried through. (ep_session_alloc rejects Block for non-streaming session types.)
	ep_session_options_init (
		&options,
		output_path,
		circular_buffer_size_in_mb,
		providers,
		providers_len,
		session_type,
		format,
		rundown_keyword,
		true,
		stream,
		sync_callback,
		callback_additional_data,
		0,
		buffering_mode);
	session_id = ep_init_session_3 (&options);
	ep_session_options_fini (&options);

ep_on_exit:

	if (providers) {
		for (int32_t i = 0; i < providers_len; ++i)
			ep_provider_config_fini (&providers [i]);
		ep_rt_object_array_free (providers);
	}

	return session_id;

ep_on_error:
	ep_exit_error_handler ();

}

void
ep_session_options_init (
	EventPipeSessionOptions* options,
	const ep_char8_t* output_path,
	uint32_t circular_buffer_size_in_mb,
	const EventPipeProviderConfiguration* providers,
	uint32_t providers_len,
	EventPipeSessionType session_type,
	EventPipeSerializationFormat format,
	uint64_t rundown_keyword,
	bool stackwalk_requested,
	IpcStream* stream,
	EventPipeSessionSynchronousCallback sync_callback,
	void* callback_additional_data,
	int user_events_data_fd,
	EventPipeBufferingMode buffering_mode)
{
	EP_ASSERT (options != NULL);

	options->output_path = output_path;
	options->circular_buffer_size_in_mb = circular_buffer_size_in_mb;
	options->providers = providers;
	options->providers_len = providers_len;
	options->session_type = session_type;
	options->format = format;
	options->rundown_keyword = rundown_keyword;
	options->stackwalk_requested = stackwalk_requested;
	options->stream = stream;
	options->sync_callback = sync_callback;
	options->callback_additional_data = callback_additional_data;
	options->user_events_data_fd = user_events_data_fd;
	options->buffering_mode = buffering_mode;
}

void
ep_session_options_fini (EventPipeSessionOptions* options)
{}

EventPipeSessionID
ep_init_session_3 (const EventPipeSessionOptions *options)
{
	ep_return_zero_if_nok (check_options_valid (options));

	ep_requires_lock_not_held ();

	EventPipeSessionID session_id = 0;

	EP_LOCK_ENTER (section1)
		session_id = session_init (options);
	EP_LOCK_EXIT (section1)

	// session_init only allocates and publishes the session inert (providers unconfigured, allow_write unset,
	// uncounted) and returns 0 on failure. A later ep_start_session call enables it - configures providers,
	// sets allow_write, bumps the count, starts the drain thread, and dispatches the provider-enable callbacks.

ep_on_exit:
	ep_requires_lock_not_held ();
	return session_id;

ep_on_error:
	session_id = 0;
	ep_exit_error_handler ();
}

void
ep_disable (EventPipeSessionID id)
{
	ep_requires_lock_not_held ();

	// ep_disable is called synchronously since the diagnostics server is
	// single threaded.  HOWEVER, if the runtime was suspended during startup,
	// then ep_finish_init might not have executed yet. Disabling a session
	// needs to either happen before we resume or after initialization. We briefly take the
	// lock to check _ep_can_start_threads to check whether we've finished initialization. We
	// also check whether we are still suspended in which case we can safely disable the session
	// without deferral.
	EP_LOCK_ENTER (section1)
		if (!_ep_can_start_threads && !ipc_stream_factory_any_suspended_ports ())
		{
			dn_vector_push_back (_ep_deferred_disable_session_ids, id);
			ep_raise_error_holding_lock (section1);
		}
	EP_LOCK_EXIT (section1)

	stop_session (id);

ep_on_exit:
	ep_requires_lock_not_held ();
	return;

ep_on_error:
	ep_exit_error_handler ();
}

EventPipeSession *
ep_get_session (EventPipeSessionID session_id)
{
	ep_requires_lock_not_held ();

	EP_LOCK_ENTER (section1)

		if (ep_volatile_load_eventpipe_state () == EP_STATE_NOT_INITIALIZED) {
			EP_ASSERT (!"EventPipe::GetSession invoked before EventPipe was initialized.");
			ep_raise_error_holding_lock (section1);
		}

		ep_raise_error_if_nok_holding_lock (is_session_id_in_collection (session_id), section1);

	EP_LOCK_EXIT (section1)

ep_on_exit:
	ep_requires_lock_not_held ();
	return (EventPipeSession *)(uintptr_t)session_id;

ep_on_error:
	session_id = 0;
	ep_exit_error_handler ();
}

bool
ep_is_session_enabled (EventPipeSessionID session_id)
{
	ep_return_false_if_nok (session_id != 0);
	return ep_volatile_load_session (ep_session_get_index ((EventPipeSession *)(uintptr_t)session_id)) != NULL;
}

void
ep_start_session (EventPipeSessionID session_id)
{
	ep_requires_lock_not_held ();

	EventPipeSession *const session = (EventPipeSession *)(uintptr_t)session_id;
	EventPipeProviderCallbackDataQueue callback_data_queue;
	EventPipeProviderCallbackData provider_callback_data;
	EventPipeProviderCallbackDataQueue *provider_callback_data_queue = NULL;

	EP_LOCK_ENTER (section1)
		ep_raise_error_if_nok_holding_lock (is_session_id_in_collection (session_id), section1);

		provider_callback_data_queue = ep_provider_callback_data_queue_init (&callback_data_queue);
		ep_raise_error_if_nok_holding_lock (provider_callback_data_queue != NULL, section1);

		// Enable the session under the lock: configure providers, set allow_write, bump number_of_sessions, and
		// collect the provider-enable callbacks onto the stack-local queue. They are dispatched below - outside
		// the lock and after the drain thread has been created - not fired inline here.
		enable_holding_lock (session, provider_callback_data_queue);

		// Session drain threads are native (no managed Thread / GC dependency), so start streaming
		// immediately even during early startup instead of deferring to ep_finish_init.
		ep_session_start_streaming (session);
	EP_LOCK_EXIT (section1)

	// Dispatch the provider-enable callbacks outside the lock. A blocking GCHeapSnapshot callback can force a
	// stop-the-world heap walk that fills the buffer and parks the producer on capacity; the drain thread was
	// already created by ep_session_start_streaming above and drains in preemptive mode, so it frees capacity
	// and wakes the parked producer whether or not it has finished starting - no pre-wait is needed.
	while (ep_provider_callback_data_queue_try_dequeue (provider_callback_data_queue, &provider_callback_data)) {
		ep_rt_prepare_provider_invoke_callback (&provider_callback_data);
		provider_invoke_callback (&provider_callback_data);
		ep_provider_callback_data_fini (&provider_callback_data);
	}

ep_on_exit:
	ep_requires_lock_not_held ();
	ep_provider_callback_data_queue_fini (provider_callback_data_queue);
	return;

ep_on_error:
	ep_exit_error_handler ();
}

bool
ep_enabled (void)
{
	return (ep_volatile_load_eventpipe_state () >= EP_STATE_INITIALIZED &&
			ep_volatile_load_number_of_sessions () > 0);
}

EventPipeProvider *
ep_create_provider (
	const ep_char8_t *provider_name,
	EventPipeCallback callback_func,
	void *callback_data)
{
	return ep_create_provider_with_events (provider_name, callback_func, callback_data, NULL);
}

EventPipeProvider *
ep_create_provider_with_events (
	const ep_char8_t *provider_name,
	EventPipeCallback callback_func,
	void *callback_data,
	const EventPipeEventTable *event_table)
{
	ep_return_null_if_nok (provider_name != NULL);
	EP_ASSERT (event_table == NULL || event_table->events_len == 0 || (event_table->definitions != NULL && event_table->events != NULL));

	ep_requires_lock_not_held ();

	EventPipeProvider *provider = NULL;
	EventPipeProviderCallbackDataQueue data_queue;
	EventPipeProviderCallbackData provider_callback_data;
	EventPipeProviderCallbackDataQueue *provider_callback_data_queue = ep_provider_callback_data_queue_init (&data_queue);

	EP_LOCK_ENTER (section1)
		provider = config_create_provider (ep_config_get (), provider_name, callback_func, callback_data, provider_callback_data_queue, event_table);
		ep_raise_error_if_nok_holding_lock (provider != NULL, section1);
	EP_LOCK_EXIT (section1)

	while (ep_provider_callback_data_queue_try_dequeue (provider_callback_data_queue, &provider_callback_data)) {
		ep_rt_prepare_provider_invoke_callback (&provider_callback_data);
		provider_invoke_callback (&provider_callback_data);
		ep_provider_callback_data_fini (&provider_callback_data);
	}

	ep_rt_notify_profiler_provider_created (provider);

ep_on_exit:
	ep_provider_callback_data_queue_fini (provider_callback_data_queue);
	ep_requires_lock_not_held ();
	return provider;

ep_on_error:
	ep_delete_provider (provider);

	provider = NULL;
	ep_exit_error_handler ();
}

void
ep_delete_provider (EventPipeProvider *provider)
{
	ep_return_void_if_nok (provider != NULL);

	ep_requires_lock_not_held ();

	// Take the lock to make sure that we don't have a race
	// between disabling tracing and deleting a provider
	// where we hold a provider after tracing has been disabled.
	bool wait_for_provider_callbacks_completion = false;
	EP_LOCK_ENTER (section1)
		// Save the provider until the end of the tracing session.
		ep_provider_set_delete_deferred (provider, true);

		// The callback func must be set to null,
		// otherwise callbacks might never stop coming.
		EP_ASSERT (provider->callback_func == NULL);

		// Calling ep_delete_provider within a Callback will result in a deadlock
		// as deleting the provider with an active tracing session will block
		// until all of the provider's callbacks are completed.
		if (provider->callbacks_pending > 0)
			wait_for_provider_callbacks_completion = true;
	EP_LOCK_EXIT (section1)

	// Block provider deletion until all pending callbacks are completed.
	// Helps prevent the EventPipeEventProvider Unregister logic from
	// freeing freeing the provider's weak reference gchandle before
	// callbacks using that handle have completed.
	if (wait_for_provider_callbacks_completion)
		ep_rt_wait_event_wait (&provider->callbacks_complete_event, EP_INFINITE_WAIT, false);

	EP_LOCK_ENTER (section2)
		if (!enabled ())
			config_delete_provider (ep_config_get (), provider);
	EP_LOCK_EXIT (section2)

ep_on_exit:
	ep_requires_lock_not_held ();
	return;

ep_on_error:
	ep_exit_error_handler ();
}

EventPipeProvider *
ep_get_provider (const ep_char8_t *provider_name)
{
	ep_return_null_if_nok (provider_name != NULL);

	ep_requires_lock_not_held ();

	EventPipeProvider *provider = NULL;

	EP_LOCK_ENTER (section1)
		provider = config_get_provider (ep_config_get (), provider_name);
		ep_raise_error_if_nok_holding_lock (provider != NULL, section1);
	EP_LOCK_EXIT (section1)

ep_on_exit:
	ep_requires_lock_not_held ();
	return provider;

ep_on_error:
	provider = NULL;
	ep_exit_error_handler ();
}

void
ep_provider_apply_current_state (
	EventPipeProvider *provider,
	EventPipeProviderStateFunc state_func,
	void *user_data)
{
	ep_return_void_if_nok (provider != NULL && state_func != NULL);

	ep_requires_lock_not_held ();

	EP_LOCK_ENTER (section1)
		state_func (provider->sessions != 0, provider->keywords, provider->provider_level, user_data);
	EP_LOCK_EXIT (section1)

ep_on_exit:
	ep_requires_lock_not_held ();
	return;

ep_on_error:
	ep_exit_error_handler ();
}

bool
ep_add_provider_to_session (
	EventPipeSessionProvider *provider,
	EventPipeSession *session)
{
	ep_return_false_if_nok (provider != NULL && session != NULL);

	ep_requires_lock_not_held ();

	bool result = false;

	EP_LOCK_ENTER (section1)
		ep_raise_error_if_nok_holding_lock (ep_session_add_session_provider (session, provider), section1);
	EP_LOCK_EXIT (section1)

	result = true;

ep_on_exit:
	ep_requires_lock_not_held ();
	return result;

ep_on_error:
	EP_ASSERT (!result);
	ep_exit_error_handler ();
}

void
ep_init (void)
{
	ep_requires_lock_not_held ();

	ep_rt_init ();

	if (ep_volatile_load_eventpipe_state () != EP_STATE_NOT_INITIALIZED) {
		EP_ASSERT (!"EventPipe already initialized.");
		return;
	}

	ep_thread_init ();

	for (uint32_t i = 0; i < EP_MAX_NUMBER_OF_SESSIONS; ++i)
		ep_volatile_store_session (i, NULL);

	ep_config_init (ep_config_get ());

	ep_event_source_init (ep_event_source_get ());

	// This calls into auto-generated code to initialize the runtime specific providers
	// and events so that the EventPipe configuration lock isn't taken at runtime
	ep_rt_init_providers_and_events ();

	// Set the sampling rate for the sample profiler.

#ifndef PERFTRACING_DISABLE_THREADS
	const uint32_t default_profiler_sample_rate_in_nanoseconds = 1000000; // 1 msec.
#else // PERFTRACING_DISABLE_THREADS
	const uint32_t default_profiler_sample_rate_in_nanoseconds = 5000000; // 5 msec.
#endif // PERFTRACING_DISABLE_THREADS

	// Allow overriding the sampling rate via DOTNET_EventPipeThreadSamplingRate (in milliseconds).
	uint32_t configured_rate_ms = ep_rt_config_value_get_sampling_rate ();
#ifdef PERFTRACING_DISABLE_THREADS
	// Reserve INT32_MAX for sampling every instrumentation point in cooperative profilers.
	if (configured_rate_ms == INT32_MAX)
		ep_sample_profiler_set_sampling_rate (0);
	else
#endif
	if (configured_rate_ms > 0)
		ep_sample_profiler_set_sampling_rate ((uint64_t)configured_rate_ms * 1000000);
	else
		ep_sample_profiler_set_sampling_rate (default_profiler_sample_rate_in_nanoseconds);

	_ep_deferred_disable_session_ids = dn_vector_alloc_t (EventPipeSessionID);

	ep_raise_error_if_nok (_ep_deferred_disable_session_ids);

	_ep_rundown_execution_checkpoints = dn_vector_ptr_alloc ();
	ep_raise_error_if_nok (_ep_rundown_execution_checkpoints);

	EP_LOCK_ENTER (section1)
		ep_volatile_store_eventpipe_state (EP_STATE_INITIALIZED);
	EP_LOCK_EXIT (section1)

	enable_default_session_via_env_variables ();

ep_on_exit:
	ep_requires_lock_not_held ();
	return;

ep_on_error:
	ep_exit_error_handler ();
}

void
ep_finish_init (void)
{
	ep_requires_lock_not_held ();

	ep_rt_init_finish ();

	// Finish startup: allow threads to start. Session drain threads already start eagerly in ep_start_session,
	// so this just lets the sample profiler begin sampling and lets the deferred session disables below replay.
	EP_LOCK_ENTER (section1)
		_ep_can_start_threads = true;
		ep_sample_profiler_can_start_sampling ();
	EP_LOCK_EXIT (section1)

	// release lock in case someone tried to disable while we held it
	// _ep_deferred_disable_session_ids is now safe to access without the
	// lock since we've set _ep_can_start_threads to true inside the lock. Anyone
	// who was waiting on that lock will see that state and not mutate the defer list
	if (ep_volatile_load_eventpipe_state () == EP_STATE_INITIALIZED) {
		if (_ep_deferred_disable_session_ids) {
			DN_VECTOR_FOREACH_BEGIN (EventPipeSessionID, session_id, _ep_deferred_disable_session_ids) {
				stop_session (session_id);
			} DN_VECTOR_FOREACH_END;
			dn_vector_clear (_ep_deferred_disable_session_ids);
		}
	}

ep_on_exit:
	ep_requires_lock_not_held ();
	return;

ep_on_error:
	ep_exit_error_handler ();
}

void
ep_shutdown (void)
{
	ep_requires_lock_not_held ();

	ep_return_void_if_nok (ep_volatile_load_eventpipe_state () != EP_STATE_SHUTTING_DOWN);
	ep_return_void_if_nok (!ep_rt_process_detach ());
	ep_return_void_if_nok (ep_volatile_load_eventpipe_state () == EP_STATE_INITIALIZED);

	EP_LOCK_ENTER (section1)
		ep_volatile_store_eventpipe_state (EP_STATE_SHUTTING_DOWN);
	EP_LOCK_EXIT (section1)

	for (uint32_t i = 0; i < EP_MAX_NUMBER_OF_SESSIONS; ++i) {
		EventPipeSession *session = ep_volatile_load_session (i);
		// Do not shut down listener sessions on shutdown, the processing thread will
		// still be trying to process events in the background until the process is torn down
		if (session && session->session_type != EP_SESSION_TYPE_LISTENER)
			ep_disable ((EventPipeSessionID)session);
	}

	if (_ep_rundown_execution_checkpoints) {
		DN_VECTOR_PTR_FOREACH_BEGIN (EventPipeExecutionCheckpoint *, checkpoint, _ep_rundown_execution_checkpoints) {
			if (checkpoint)
				ep_rt_utf8_string_free (checkpoint->name);
		} DN_VECTOR_PTR_FOREACH_END;
		dn_vector_ptr_free (_ep_rundown_execution_checkpoints);
		_ep_rundown_execution_checkpoints = NULL;
	}

	dn_vector_free (_ep_deferred_disable_session_ids);
	_ep_deferred_disable_session_ids = NULL;

ep_on_exit:
	ep_requires_lock_not_held ();
	ep_rt_shutdown ();
	return;

ep_on_error:
	ep_exit_error_handler ();
}

EventPipeEventMetadataEvent *
ep_build_event_metadata_event (
	EventPipeEventInstance *event_instance,
	uint32_t metadata_id)
{
	ep_return_null_if_nok (event_instance != NULL);
	return ep_config_build_event_metadata_event (ep_config_get (), event_instance, metadata_id);
}

void
ep_write_event (
	EventPipeEvent *ep_event,
	uint8_t *data,
	uint32_t data_len,
	const uint8_t *activity_id,
	const uint8_t *related_activity_id)
{
	ep_return_void_if_nok (ep_event != NULL);

	EventPipeEventPayload payload;
	EventPipeEventPayload *event_payload = ep_event_payload_init (&payload, data, data_len);

	write_event (ep_event, event_payload, activity_id, related_activity_id);

	ep_event_payload_fini (event_payload);
}

void
ep_write_event_2 (
	EventPipeEvent *ep_event,
	EventData *event_data,
	uint32_t event_data_len,
	const uint8_t *activity_id,
	const uint8_t *related_activity_id)
{
	ep_return_void_if_nok (ep_event != NULL);

	EventPipeEventPayload payload;
	EventPipeEventPayload *event_payload = ep_event_payload_init_2 (&payload, event_data, event_data_len);

	write_event (ep_event, event_payload, activity_id, related_activity_id);

	ep_event_payload_fini (event_payload);
}

void
ep_write_sample_profile_event (
	ep_rt_thread_handle_t sampling_thread,
	EventPipeEvent *ep_event,
	ep_rt_thread_handle_t target_thread,
	EventPipeStackContents *stack,
	uint8_t *event_data,
	uint32_t event_data_len)
{
	ep_return_void_if_nok (ep_event != NULL);

	EventPipeEventPayload payload;
	EventPipeEventPayload *event_payload = ep_event_payload_init (&payload, event_data, event_data_len);

	write_event_2 (
		sampling_thread,
		ep_event,
		event_payload,
		NULL,
		NULL,
		target_thread,
		stack);

	ep_event_payload_fini (event_payload);
}

EventPipeEventInstance *
ep_get_next_event (EventPipeSessionID session_id)
{
	ep_requires_lock_not_held ();

	// Only fetch the next event if a tracing session exists.
	// The buffer manager is not disposed until the process is shutdown.
	EventPipeSession *const session = ep_get_session (session_id);
	return session ? ep_session_get_next_event (session) : NULL;
}

EventPipeWaitHandle
ep_get_wait_handle (EventPipeSessionID session_id)
{
	EventPipeSession *const session = ep_get_session (session_id);
	return session ? ep_rt_wait_event_get_wait_handle (ep_session_get_wait_event (session)) : 0;
}

bool
ep_add_rundown_execution_checkpoint (
	const ep_char8_t *name,
	ep_timestamp_t timestamp)
{
	ep_requires_lock_not_held ();

	bool result = false;

	EventPipeExecutionCheckpoint *exec_checkpoint = ep_execution_checkpoint_alloc (name, timestamp);
	ep_raise_error_if_nok (exec_checkpoint != NULL);

	EP_LOCK_ENTER (section1)
		ep_raise_error_if_nok_holding_lock (dn_vector_ptr_push_back (_ep_rundown_execution_checkpoints, exec_checkpoint), section1);
		exec_checkpoint = NULL;
	EP_LOCK_EXIT (section1)

	result = true;

ep_on_exit:
	ep_requires_lock_not_held ();
	return result;

ep_on_error:
	ep_execution_checkpoint_free (exec_checkpoint);
	EP_ASSERT (result == false);
	ep_exit_error_handler ();
}

/*
 * EventPipeProviderCallbackDataQueue.
 */

bool
ep_provider_callback_data_queue_enqueue (
	EventPipeProviderCallbackDataQueue *provider_callback_data_queue,
	EventPipeProviderCallbackData *provider_callback_data)
{
	EP_ASSERT (provider_callback_data_queue != NULL);
	EventPipeProviderCallbackData *provider_callback_data_move = ep_provider_callback_data_alloc_move (provider_callback_data);
	ep_raise_error_if_nok (provider_callback_data_move != NULL);
	ep_raise_error_if_nok (dn_queue_push (ep_provider_callback_data_queue_get_queue (provider_callback_data_queue), provider_callback_data_move));

	return true;

ep_on_error:
	ep_provider_callback_data_free (provider_callback_data_move);
	return false;
}

bool
ep_provider_callback_data_queue_try_dequeue (
	EventPipeProviderCallbackDataQueue *provider_callback_data_queue,
	EventPipeProviderCallbackData *provider_callback_data)
{
	EP_ASSERT (provider_callback_data_queue != NULL);

	dn_queue_t *queue = ep_provider_callback_data_queue_get_queue (provider_callback_data_queue);
	ep_return_false_if_nok (!dn_queue_empty (queue));

	EventPipeProviderCallbackData *value = *dn_queue_front_t (queue, EventPipeProviderCallbackData *);
	dn_queue_pop (queue);

	ep_raise_error_if_nok (value != NULL);
	ep_provider_callback_data_init_move (provider_callback_data, value);
	ep_provider_callback_data_free (value);

	return true;

ep_on_error:
	return false;
}

/*
 * EventPipeSystemTime.
 */

void
ep_system_time_set (
	EventPipeSystemTime *system_time,
	uint16_t year,
	uint16_t month,
	uint16_t day_of_week,
	uint16_t day,
	uint16_t hour,
	uint16_t minute,
	uint16_t second,
	uint16_t milliseconds)
{
	EP_ASSERT (system_time != NULL);
	system_time->year = year;
	system_time->month = month;
	system_time->day_of_week = day_of_week;
	system_time->day = day;
	system_time->hour = hour;
	system_time->minute = minute;
	system_time->second = second;
	system_time->milliseconds = milliseconds;
}

void
ep_ipc_stream_factory_callback_set (EventPipeIpcStreamFactorySuspendedPortsCallback suspended_ports_callback)
{
	_ep_ipc_stream_factory_suspended_ports_callback = suspended_ports_callback;
}

#endif /* !defined(EP_INCLUDE_SOURCE_FILES) || defined(EP_FORCE_INCLUDE_SOURCE_FILES) */
#endif /* ENABLE_PERFTRACING */

#if !defined(ENABLE_PERFTRACING) || (defined(EP_INCLUDE_SOURCE_FILES) && !defined(EP_FORCE_INCLUDE_SOURCE_FILES))
extern const char quiet_linker_empty_file_warning_eventpipe;
const char quiet_linker_empty_file_warning_eventpipe = 0;
#endif
