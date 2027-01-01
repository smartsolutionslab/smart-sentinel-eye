# Verification 542: A late revocation ends the integration it was meant for, and no other

**Phase**: 5 and 6 · **Tasks**: T017 to T019 · **Date**: 2027-01-01

## What was observed

The Aspire stack ran on the development machine, with a throwaway test driving the public endpoints. Keycloak was paused
(`docker pause`) while the integration was revoked, until the revocation was waiting for its next attempt. Then the name
was registered again, Keycloak resumed, and the new integration was rotated.

| Moment | Observation |
|---|---|
| Keycloak paused, revoked | `WebhookIntegrationRevokedV1 Scheduled 1` in Identity's inbox, the client still active |
| After the new rotation | The old client is `disabled`, a new one is `active` |
| Secrets | `old secret grants=False new secret grants=True` |
| Five seconds later | `old token delivery=Unauthorized`, `new token delivery=Unauthorized` |
| After the late revocation ran | `WebhookIntegrationRevokedV1 Handled 1`, the same new client still `active` and enabled in Keycloak |
| Within a few minutes | `new token delivery=Created`, `old token delivery=Unauthorized` |

The new client's tokens are refused at first. That is the rule of ADR-0160, and the spec accepts it.

In an earlier run the revocation was still on its way when Keycloak resumed. The rotation was then refused with
`409 AGGREGATE_VERSION_STALE`, as planned, and can be repeated.

**Redelivery.** `LateWebhookRevocationIntegrationTests` delivers the old revocation again over RabbitMQ. With the
revocation naming its registration but without the fix, the new client was disabled:

```
Shouldly.ShouldAssertException : await IsEnabledAsync(clientId)
    should be True but was False
    the revocation was the first registration's
```

**Races.** `RotateRevokeRaceIntegrationTests`, `WebhookRevocationDisablesClientIntegrationTests` and the new class ran
five times on the final version: 40 of 40 passed, including the check for dead letters.

**Migration.** Applied to a database that already held a webhook client: the client stays active, its registration is
empty.

**Latency:** N/A, control plane.

## Comparisons removed on purpose

Each was put back after the named test had failed.

| Removed | Test that failed |
|---|---|
| A disable compares the registration | `A_message_about_an_earlier_registration_leaves_the_new_client_enabled`, both messages |
| A rotation recognises a client left over | `A_client_left_over_from_an_earlier_registration_is_ended_and_a_new_one_is_created` |
| The name is checked again before the client left over is ended | `A_client_of_a_later_registration_is_not_taken_for_one_left_over` |
| The check after the save sees that the name moved on | `A_new_client_is_disabled_when_the_name_is_registered_again_during_the_rotation` |
| The name was released before | `An_unassigned_client_stays_unassigned_when_it_may_belong_to_an_earlier_registration` |
| EventIngestion compares the registration of a rotation | `A_rotation_of_an_earlier_registration_does_not_bind_the_new_one_whatever_its_time` |
| Keycloak's stamp is compared | `The_client_of_another_registration_is_not_disabled` |
| A new client continues the versions | `The_version_of_an_ended_client_does_not_rotate_the_next_one` |

## Findings of the reviews

| Finding | Outcome |
|---|---|
| A disable that is overtaken on its way to Keycloak hits the next client, because it goes by the client id | Fixed for the revocation and for the repeated disable after a secret roll |
| The version of an ended client fitted the next one, which starts at 0 again | Fixed. This also closes the case where the revocation was on time, which `develop` has today |
| A rotation that is overtaken rolls the next client's secret and hands it to its caller | Fixed. `develop` has this today |
| The revocation of a later registration no longer ends an earlier one's client whose own revocation was lost | Accepted, see the risks in `plan.md`. The lost revocation is on the dead-letter queue and has its own metric. The skip stays at Information, because it is the normal outcome of a late revocation |

## Not covered

- Old and new versions of the services side by side were not run. The tests only cover messages without the new field.
- The overtaken disable and the overtaken secret roll were shown with a fake Keycloak, not provoked on the stack.
- The three tests for MQTT access control need the repository's own Mosquitto image, which could not be built here. CI runs them.
