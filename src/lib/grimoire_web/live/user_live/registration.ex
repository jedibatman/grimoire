defmodule GrimoireWeb.UserLive.Registration do
  @moduledoc """
  Compatibility redirect that sends legacy registration routes to the unified login page.
  """

  use GrimoireWeb, :live_view

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-xl rounded-[2rem] border border-base-300/70 bg-base-100/90 p-8 text-center shadow-xl shadow-amber-950/10">
        <.header>
          Redirecting to the unified access flow
          <:subtitle>
            Grimoire now uses a single sign-in and sign-up page for email magic links and external
            providers.
          </:subtitle>
        </.header>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(_params, _session, socket) do
    {:ok, push_navigate(socket, to: ~p"/users/log-in")}
  end
end
