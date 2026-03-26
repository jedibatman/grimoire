FROM hexpm/elixir:1.19.5-erlang-26.2.5.2-debian-bookworm-20260316 AS dev

RUN apt-get update \
  && apt-get install -y --no-install-recommends build-essential ca-certificates curl git inotify-tools postgresql-client \
  && rm -rf /var/lib/apt/lists/*

WORKDIR /app

ENV MIX_ENV=dev \
    PHX_HOST=localhost \
    GRIMOIRE_HTTP_IP=0.0.0.0 \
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

EXPOSE 4000

CMD ["sh", "-lc", "mix assets.setup && mix assets.build && mix ecto.create && mix ecto.migrate && mix phx.server"]
