#!/bin/bash
set -e

# Validate the optional per-replica budget before touching a running container.
if [[ -v Oss__DownloadConcurrency && ! "${Oss__DownloadConcurrency}" =~ ^[1-9][0-9]{0,3}$ ]]; then
  echo "Oss__DownloadConcurrency must be an integer from 1 to 9999." >&2
  exit 2
fi

for flag in Oss__MaintenanceMode Oss__DedicatedBucket; do
  if [[ -v $flag && ! ${!flag} =~ ^([Tt][Rr][Uu][Ee]|[Ff][Aa][Ll][Ss][Ee])$ ]]; then
    echo "$flag must be true or false." >&2
    exit 2
  fi
done

pool_args=()
if [[ -n ${Database__Pool__MaximumSize+x} ]]; then
  if [[ ! $Database__Pool__MaximumSize =~ ^[1-9][0-9]{0,8}$ ]]; then
    echo "Database__Pool__MaximumSize must be a positive integer (up to nine digits)." >&2
    exit 2
  fi
  pool_args+=(-e Database__Pool__MaximumSize)
fi
if [[ -n ${Database__Pool__MinimumSize+x} ]]; then
  if [[ ! $Database__Pool__MinimumSize =~ ^(0|[1-9][0-9]{0,8})$ ]] ||
     (( Database__Pool__MinimumSize > ${Database__Pool__MaximumSize:-100} )); then
    echo "Invalid Database__Pool__MinimumSize for the selected budget." >&2
    exit 2
  fi
  pool_args+=(-e Database__Pool__MinimumSize)
fi
if [[ -n ${Database__ApplicationName:-} ]]; then
  pool_args+=(-e Database__ApplicationName)
fi
for key in Database__Pool__IdleLifetimeSeconds Database__Pool__PruningIntervalSeconds; do
  if [[ -v $key ]]; then
    if [[ ! ${!key} =~ ^[1-9][0-9]{0,8}$ ]]; then
      echo "$key must be a positive integer in seconds." >&2
      exit 2
    fi
    pool_args+=(-e "$key")
  fi
done
if [[ -v Database__Pool__IdleLifetimeSeconds && -v Database__Pool__PruningIntervalSeconds ]] &&
   (( Database__Pool__IdleLifetimeSeconds < Database__Pool__PruningIntervalSeconds )); then
  echo "Database pool idle lifetime must cover the pruning interval." >&2
  exit 2
fi

IMAGE_NAME="${STUDIA_IMAGE:?Set STUDIA_IMAGE to the released Studia image tag or digest}"
CONTAINER_NAME="ruoyu-student"
Port="5005"

CONSUL_HTTP_ADDR="${CONSUL_HTTP_ADDR:-host.docker.internal:8500}"
CONSUL_TOKEN="${CONSUL_TOKEN:-}"

DB_NAME="ruoyu_study_student"

# Optional local service identity is supplied only by deployment-owned files.
SERVICE_AUTH_ARGS=()
if [ -n "${STUDENT_SERVICE_AUTH_ENV_FILE:-}" ] || [ -n "${STUDENT_SERVICE_AUTH_PUBLIC_KEYS_DIR:-}" ]; then
    : "${STUDENT_SERVICE_AUTH_ENV_FILE:?A protected service authentication env file is required}"
    : "${STUDENT_SERVICE_AUTH_PUBLIC_KEYS_DIR:?Service authentication key material is required}"
    test -f "${STUDENT_SERVICE_AUTH_ENV_FILE}"
    test "$(stat -c '%a' "${STUDENT_SERVICE_AUTH_ENV_FILE}")" = 600
    test "${STUDENT_SERVICE_AUTH_PUBLIC_KEYS_DIR:0:1}" = /
    case "${STUDENT_SERVICE_AUTH_PUBLIC_KEYS_DIR}" in *','*|*$'\n'*|*$'\r'*) exit 2 ;; esac
    test -d "${STUDENT_SERVICE_AUTH_PUBLIC_KEYS_DIR}"
    SERVICE_AUTH_ARGS+=(--env-file "${STUDENT_SERVICE_AUTH_ENV_FILE}" --mount "type=bind,source=${STUDENT_SERVICE_AUTH_PUBLIC_KEYS_DIR},target=/run/ruoyu/mistake-public-keys,readonly")
fi

# Lexarbor supplies separate credentials for the catalog and optional notebook integration.
LEXARBOR_ARGS=()
if [ -n "${STUDENT_LEXARBOR_ENV_FILE:-}" ]; then
    if [[ "$STUDENT_LEXARBOR_ENV_FILE" != /* ]] ||
       [ ! -f "$STUDENT_LEXARBOR_ENV_FILE" ] ||
       [ ! -r "$STUDENT_LEXARBOR_ENV_FILE" ] ||
       [ "$(stat -c '%a' "$STUDENT_LEXARBOR_ENV_FILE")" != 600 ]; then
        echo "FAIL: STUDENT_LEXARBOR_ENV_FILE must be an absolute path to a readable mode-0600 file." >&2
        exit 1
    fi
    LEXARBOR_ARGS+=(--env-file "$STUDENT_LEXARBOR_ENV_FILE")
fi

# Optional AI provider for candidate sign-in lines (LoginQuoteAi). By default the same
# OpenAI-compatible provider as Mistake's analysis (VL_*); without a key the console adds lines by hand.
LOGIN_QUOTE_AI_API_KEY="${LOGIN_QUOTE_AI_API_KEY:-${VL_API_KEY:-}}"
LOGIN_QUOTE_AI_ARGS=()
if [ -n "$LOGIN_QUOTE_AI_API_KEY" ]; then
    LOGIN_QUOTE_AI_ARGS+=(-e "LoginQuoteAi__ApiKey=${LOGIN_QUOTE_AI_API_KEY}")
    LOGIN_QUOTE_AI_ARGS+=(-e "LoginQuoteAi__BaseUrl=${LOGIN_QUOTE_AI_BASE_URL:-${VL_API_BASE_URL:-https://api.stepfun.com/v1}}")
    LOGIN_QUOTE_AI_ARGS+=(-e "LoginQuoteAi__Model=${LOGIN_QUOTE_AI_MODEL:-${VL_MODEL:-step-3.7-flash}}")
fi

docker pull "$IMAGE_NAME"

if [ -n "$(docker ps -q --filter "name=^/${CONTAINER_NAME}$")" ]; then
    echo "Container is already running, stopping it..."
    docker stop "$CONTAINER_NAME"
fi
if [ -n "$(docker ps -aq --filter "name=^/${CONTAINER_NAME}$")" ]; then
    echo "Removing old container..."
    docker rm "$CONTAINER_NAME"
fi

docker run -d \
  ${SERVICE_AUTH_ARGS[@]+"${SERVICE_AUTH_ARGS[@]}"} \
  ${LEXARBOR_ARGS[@]+"${LEXARBOR_ARGS[@]}"} \
  --name "$CONTAINER_NAME" \
  --restart unless-stopped \
  --log-opt max-size="${CONTAINER_LOG_MAX_SIZE:-20m}" \
  --log-opt max-file="${CONTAINER_LOG_MAX_FILE:-3}" \
  -p "${Port}:5005" \
  -e TZ=Asia/Shanghai \
  -e Admin__Oidc__BrowserOrigin -e Admin__Oidc__Authority -e Admin__Oidc__ClientId \
  -e Admin__Oidc__ClientSecret -e Admin__Oidc__RedirectUri \
  -e CONSUL_HTTP_ADDR="${CONSUL_HTTP_ADDR}" \
  -e CONSUL_TOKEN="${CONSUL_TOKEN}" \
  -e AdminStudentDirectory__EmendaApiKey="${STUDIA_ADMIN_DIRECTORY_EMENDA_API_KEY:-}" \
  -e Oss__MaintenanceMode -e Oss__DedicatedBucket \
  -e Oss__DownloadConcurrency \
  "${pool_args[@]}" \
  -e Database__Name="${DB_NAME}" \
  ${LOGIN_QUOTE_AI_ARGS[@]+"${LOGIN_QUOTE_AI_ARGS[@]}"} \
  "$IMAGE_NAME"
