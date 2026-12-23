// SPDX-License-Identifier: LicenseRef-AGPL-3.0-only-OpenSSL

#include <chiaki/congestioncontrol.h>
#include <chiaki/time.h>

#define CONGESTION_CONTROL_INTERVAL_MS 200

// While there is loss in either direction, one log line this often says how much: packets from the console that never
// arrived (measured, before clamping to packet_loss_max) and reliable packets to the console that had to be sent again
// or were never acknowledged. Silent on a clean network. Tells "the network drops the video" from "the console doesn't
// get our packets" (heartbeats, IDR requests) apart in a user's log (CouchSubs GitHub #593).
#define CONGESTION_CONTROL_LOG_INTERVAL_MS 5000

static void *congestion_control_thread_func(void *user)
{
	ChiakiCongestionControl *control = user;
	chiaki_thread_set_affinity(CHIAKI_THREAD_NAME_CONGESTION);

	ChiakiErrorCode err = chiaki_bool_pred_cond_lock(&control->stop_cond);
	if(err != CHIAKI_ERR_SUCCESS)
		return NULL;

	ChiakiTakionSendBuffer *send_buffer = &control->takion->send_buffer;
	uint64_t log_since_ms = chiaki_time_now_monotonic_ms();
	uint64_t log_received = 0, log_lost = 0;
	uint32_t log_resent = send_buffer->resent, log_given_up = send_buffer->given_up;

	while(true)
	{
		err = chiaki_bool_pred_cond_timedwait(&control->stop_cond, CONGESTION_CONTROL_INTERVAL_MS);
		if(err != CHIAKI_ERR_TIMEOUT)
			break;

		uint64_t received;
		uint64_t lost;
		chiaki_packet_stats_get(control->stats, true, &received, &lost);
		ChiakiTakionCongestionPacket packet = { 0 };
		uint64_t total = received + lost;
		control->packet_loss = total > 0 ? (double)lost / total : 0;

		log_received += received;
		log_lost += lost;
		uint64_t now_ms = chiaki_time_now_monotonic_ms();
		if(now_ms - log_since_ms >= CONGESTION_CONTROL_LOG_INTERVAL_MS)
		{
			uint32_t resent = send_buffer->resent - log_resent;
			uint32_t given_up = send_buffer->given_up - log_given_up;
			if(log_lost || resent || given_up)
			{
				uint64_t log_total = log_received + log_lost;
				CHIAKI_LOGI(control->takion->log, "Network in the last %u ms: from the console %llu of %llu packets lost (%.1f%%), "
					"to the console %u packets sent again and %u never acknowledged",
					(unsigned int)(now_ms - log_since_ms), (unsigned long long)log_lost, (unsigned long long)log_total,
					log_total ? 100.0 * (double)log_lost / (double)log_total : 0.0, (unsigned int)resent, (unsigned int)given_up);
			}
			log_since_ms = now_ms;
			log_received = log_lost = 0;
			log_resent += resent;
			log_given_up += given_up;
		}
		if(control->packet_loss > control->packet_loss_max)
		{
			CHIAKI_LOGD(control->takion->log, "Clamping reported packet loss: measured=%.1f%% reported_max=%.1f%%",
				control->packet_loss * 100.0, control->packet_loss_max * 100.0);
			lost = total * control->packet_loss_max;
			received = total - lost;
		}
		packet.received = (uint16_t)received;
		packet.lost = (uint16_t)lost;
		CHIAKI_LOGV(control->takion->log, "Sending Congestion Control Packet, received: %u, lost: %u",
			(unsigned int)packet.received, (unsigned int)packet.lost);
		chiaki_takion_send_congestion(control->takion, &packet);
	}

	chiaki_bool_pred_cond_unlock(&control->stop_cond);
	return NULL;
}

CHIAKI_EXPORT ChiakiErrorCode chiaki_congestion_control_start(ChiakiCongestionControl *control, ChiakiTakion *takion, ChiakiPacketStats *stats, double packet_loss_max)
{
	control->takion = takion;
	control->stats = stats;
	control->packet_loss_max = packet_loss_max;
	control->packet_loss = 0;

	ChiakiErrorCode err = chiaki_bool_pred_cond_init(&control->stop_cond);
	if(err != CHIAKI_ERR_SUCCESS)
		return err;

	err = chiaki_thread_create(&control->thread, congestion_control_thread_func, control);
	if(err != CHIAKI_ERR_SUCCESS)
	{
		chiaki_bool_pred_cond_fini(&control->stop_cond);
		return err;
	}

	chiaki_thread_set_name(&control->thread, "Chiaki Congestion Control");

	return CHIAKI_ERR_SUCCESS;
}

CHIAKI_EXPORT ChiakiErrorCode chiaki_congestion_control_stop(ChiakiCongestionControl *control)
{
	ChiakiErrorCode err = chiaki_bool_pred_cond_signal(&control->stop_cond);
	if(err != CHIAKI_ERR_SUCCESS)
		return err;

	err = chiaki_thread_join(&control->thread, NULL);
	if(err != CHIAKI_ERR_SUCCESS)
		return err;
	control->thread.thread = 0;

	return chiaki_bool_pred_cond_fini(&control->stop_cond);
}
