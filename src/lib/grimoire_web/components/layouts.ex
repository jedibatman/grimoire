defmodule GrimoireWeb.Layouts do
  @moduledoc """
  This module holds layouts and related functionality
  used by your application.
  """
  use GrimoireWeb, :html

  alias Grimoire.Accounts

  # Embed all files in layouts/* within this module.
  # The default root.html.heex file contains the HTML
  # skeleton of your application, namely HTML headers
  # and other static content.
  embed_templates "layouts/*"

  @doc """
  Renders your app layout.

  This function is typically invoked from every template,
  and it often contains your application menu, sidebar,
  or similar.

  ## Examples

      <Layouts.app flash={@flash}>
        <h1>Content</h1>
      </Layouts.app>

  """
  attr :flash, :map, required: true, doc: "the map of flash messages"

  attr :current_scope, :map,
    default: nil,
    doc: "the current [scope](https://hexdocs.pm/phoenix/scopes.html)"

  attr :content_width, :string,
    default: "default",
    doc: "use wide for workspaces that should use nearly the full viewport"

  slot :inner_block, required: true

  def app(assigns) do
    ~H"""
    <div class="min-h-screen bg-[radial-gradient(circle_at_top,_rgba(251,191,36,0.1),_transparent_28%),linear-gradient(180deg,_rgba(255,247,237,0.88)_0%,_rgba(255,255,255,1)_24%,_rgba(245,245,244,0.92)_100%)] dark:bg-[radial-gradient(circle_at_top,_rgba(245,158,11,0.12),_transparent_22%),linear-gradient(180deg,_rgba(23,23,23,1)_0%,_rgba(28,25,23,1)_40%,_rgba(12,10,9,1)_100%)]">
      <header
        id="site-header"
        class="sticky top-0 z-40 border-b border-base-300/70 bg-base-100/80 backdrop-blur-xl supports-[backdrop-filter]:bg-base-100/70"
      >
        <div class="mx-auto flex max-w-6xl flex-col gap-4 px-6 py-4 lg:flex-row lg:flex-nowrap lg:items-center lg:justify-between lg:px-8">
          <div class="flex flex-col gap-4 lg:flex-row lg:flex-nowrap lg:items-center">
            <.link navigate={~p"/"} class="group flex items-center gap-3">
              <div class="overflow-hidden rounded-lg bg-neutral shadow-lg shadow-amber-900/20 transition-transform group-hover:-translate-y-0.5">
                <img
                  src={~p"/images/grimoire-emblem-192.png"}
                  alt="Grimoire emblem"
                  class="size-11 object-cover"
                />
              </div>
              <div>
                <p class="font-serif text-[1.7rem] leading-none tracking-tight text-amber-950 dark:text-base-content">
                  Grimoire
                </p>
                <p class="text-[0.68rem] uppercase tracking-[0.32em] text-base-content/55">
                  Collection and deck lab
                </p>
              </div>
            </.link>

            <nav id="site-nav" class="flex flex-wrap items-center gap-2 lg:flex-nowrap">
              <.nav_link navigate={~p"/"}>Home</.nav_link>
              <.nav_link :if={signed_in?(@current_scope)} navigate={~p"/catalog/mtg/cards"}>
                Catalog
              </.nav_link>
              <.nav_link :if={signed_in?(@current_scope)} navigate={~p"/cards"}>Collection</.nav_link>
              <.nav_link :if={signed_in?(@current_scope)} navigate={~p"/decks"}>Decks</.nav_link>
              <.nav_link :if={analytics_access_enabled?(@current_scope)} navigate={~p"/analytics"}>
                Analytics
              </.nav_link>
              <.nav_link :if={admin_access_enabled?(@current_scope)} navigate={~p"/admin"}>
                Admin
              </.nav_link>
              <.nav_link href={~p"/api/docs"}>API Docs</.nav_link>
              <.nav_link :if={signed_in?(@current_scope)} navigate={~p"/users/settings"}>
                Settings
              </.nav_link>
            </nav>
          </div>

          <div
            id="site-header-actions"
            class="flex flex-wrap items-center gap-3 lg:flex-nowrap lg:justify-end"
          >
            <.theme_toggle />

            <div :if={signed_in?(@current_scope)} class="flex flex-wrap items-center gap-3">
              <div class="rounded-lg border border-base-300 bg-base-100 px-4 py-2 text-sm text-base-content/75 shadow-sm">
                {@current_scope.user.email}
              </div>
              <.link href={~p"/users/log-out"} method="delete" class="btn btn-ghost">
                Log out
              </.link>
            </div>

            <div :if={!signed_in?(@current_scope)} class="flex flex-wrap items-center gap-2">
              <.link navigate={~p"/users/log-in"} class="btn btn-primary">
                Access account
              </.link>
            </div>
          </div>
        </div>
      </header>

      <main class="px-6 py-8 lg:px-8">
        <div class={app_content_class(@content_width)}>
          {render_slot(@inner_block)}
        </div>
      </main>
      <.flash_group flash={@flash} />
    </div>
    """
  end

  defp app_content_class("wide"), do: "mx-auto w-full max-w-none space-y-4"
  defp app_content_class(_width), do: "mx-auto max-w-6xl space-y-4"

  @doc """
  Shows the flash group with standard titles and content.

  ## Examples

      <.flash_group flash={@flash} />
  """
  attr :flash, :map, required: true, doc: "the map of flash messages"
  attr :id, :string, default: "flash-group", doc: "the optional id of flash container"

  def flash_group(assigns) do
    ~H"""
    <div id={@id} aria-live="polite">
      <.flash kind={:info} flash={@flash} />
      <.flash kind={:error} flash={@flash} />

      <.flash
        id="client-error"
        kind={:error}
        title={gettext("We can't find the internet")}
        phx-disconnected={show(".phx-client-error #client-error") |> JS.remove_attribute("hidden")}
        phx-connected={hide("#client-error") |> JS.set_attribute({"hidden", ""})}
        hidden
      >
        {gettext("Attempting to reconnect")}
        <.icon name="hero-arrow-path" class="ml-1 size-3 motion-safe:animate-spin" />
      </.flash>

      <.flash
        id="server-error"
        kind={:error}
        title={gettext("Something went wrong!")}
        phx-disconnected={show(".phx-server-error #server-error") |> JS.remove_attribute("hidden")}
        phx-connected={hide("#server-error") |> JS.set_attribute({"hidden", ""})}
        hidden
      >
        {gettext("Attempting to reconnect")}
        <.icon name="hero-arrow-path" class="ml-1 size-3 motion-safe:animate-spin" />
      </.flash>
    </div>
    """
  end

  @doc """
  Provides dark vs light theme toggle based on themes defined in app.css.

  See <head> in root.html.heex which applies the theme before page load.
  """
  def theme_toggle(assigns) do
    ~H"""
    <div
      id="theme-toggle"
      class="inline-flex items-center gap-1 rounded-lg border border-base-300/80 bg-base-200/90 p-1 shadow-inner"
    >
      <button
        type="button"
        aria-label="Use system theme"
        class="rounded-md p-2 text-base-content/80 transition hover:bg-base-100/80 hover:text-base-content [[data-theme-preference=system]_&]:bg-base-100 [[data-theme-preference=system]_&]:text-base-content [[data-theme-preference=system]_&]:shadow-sm"
        phx-click={JS.dispatch("phx:set-theme")}
        data-phx-theme="system"
      >
        <.icon name="hero-computer-desktop-micro" class="size-4" />
      </button>

      <button
        type="button"
        aria-label="Use light theme"
        class="rounded-md p-2 text-base-content/80 transition hover:bg-base-100/80 hover:text-base-content [[data-theme-preference=light]_&]:bg-base-100 [[data-theme-preference=light]_&]:text-base-content [[data-theme-preference=light]_&]:shadow-sm"
        phx-click={JS.dispatch("phx:set-theme")}
        data-phx-theme="light"
      >
        <.icon name="hero-sun-micro" class="size-4" />
      </button>

      <button
        type="button"
        aria-label="Use dark theme"
        class="rounded-md p-2 text-base-content/80 transition hover:bg-base-100/80 hover:text-base-content [[data-theme-preference=dark]_&]:bg-base-100 [[data-theme-preference=dark]_&]:text-base-content [[data-theme-preference=dark]_&]:shadow-sm"
        phx-click={JS.dispatch("phx:set-theme")}
        data-phx-theme="dark"
      >
        <.icon name="hero-moon-micro" class="size-4" />
      </button>
    </div>
    """
  end

  attr :navigate, :string, default: nil
  attr :href, :string, default: nil
  attr :rest, :global
  slot :inner_block, required: true

  defp nav_link(assigns) do
    ~H"""
    <.link
      navigate={@navigate}
      href={@href}
      class="rounded-lg px-3 py-2 text-sm font-medium text-base-content/70 transition hover:bg-base-100 hover:text-base-content"
      {@rest}
    >
      {render_slot(@inner_block)}
    </.link>
    """
  end

  defp signed_in?(%{user: user}) when not is_nil(user), do: true
  defp signed_in?(_scope), do: false

  defp analytics_access_enabled?(scope), do: Accounts.has_product_capability?(scope, :analytics)

  defp admin_access_enabled?(%{user: %{is_admin: true}}), do: true
  defp admin_access_enabled?(_scope), do: false
end
