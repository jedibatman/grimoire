FROM rust:1.88-bookworm AS recognizer-builder

WORKDIR /src/native/recognizer

COPY native/recognizer/Cargo.toml native/recognizer/Cargo.lock ./
COPY native/recognizer/src ./src
COPY native/recognizer/assets/reference ./assets/reference

RUN cargo build --release --locked

FROM hexpm/elixir:1.19.5-erlang-26.2.5.2-debian-bookworm-20260316 AS dev

RUN apt-get update \
  && apt-get install -y --no-install-recommends build-essential ca-certificates curl git inotify-tools postgresql-client \
  && rm -rf /var/lib/apt/lists/*

WORKDIR /app

ENV MIX_ENV=dev \
    PHX_HOST=localhost \
    GRIMOIRE_HTTP_IP=0.0.0.0 \
    GRIMOIRE_CODE_RELOADER=false \
    PORT=4000 \
    HOME=/root \
    LANG=C.UTF-8 \
    LC_ALL=C.UTF-8

RUN mix local.hex --force \
  && mix local.rebar --force

COPY mix.exs mix.lock ./
COPY src/config src/config
RUN mix deps.get

COPY . .
RUN mix compile

COPY --from=recognizer-builder /src/native/recognizer/target/release/recognizer /opt/grimoire/recognition/bin/recognizer
COPY --from=recognizer-builder /src/native/recognizer/assets/reference /opt/grimoire/recognition/assets/reference

EXPOSE 4000

CMD ["mix", "phx.server"]
