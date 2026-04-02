defmodule Grimoire.Accounts do
  @moduledoc """
  The Accounts context.
  """

  import Ecto.Query, warn: false
  alias Grimoire.Repo

  alias Grimoire.Accounts.{ExternalIdentity, Scope, User, UserNotifier, UserToken}
  alias Grimoire.Localization

  @product_tier_capabilities %{
    free: [],
    premium: [:analytics]
  }
  @default_product_tier :free
  @product_tiers Map.keys(@product_tier_capabilities)

  @type product_tier :: :free | :premium
  @type product_capability :: :analytics

  ## Database getters

  @doc """
  Gets a user by email.

  ## Examples

      iex> get_user_by_email("foo@example.com")
      %User{}

      iex> get_user_by_email("unknown@example.com")
      nil

  """
  def get_user_by_email(email) when is_binary(email) do
    case normalize_email(email) do
      nil ->
        nil

      normalized_email ->
        Repo.get_by(User, email: normalized_email) |> resolve_user_product_access()
    end
  end

  @doc """
  Gets a user by email and password.

  ## Examples

      iex> get_user_by_email_and_password("foo@example.com", "correct_password")
      %User{}

      iex> get_user_by_email_and_password("foo@example.com", "invalid_password")
      nil

  """
  def get_user_by_email_and_password(email, password)
      when is_binary(email) and is_binary(password) do
    user =
      case normalize_email(email) do
        nil -> nil
        normalized_email -> Repo.get_by(User, email: normalized_email)
      end

    if User.valid_password?(user, password) do
      resolve_user_product_access(user)
    end
  end

  @doc """
  Gets a single user.

  Returns `nil` when the user does not exist.
  """
  def get_user(id), do: Repo.get(User, id) |> resolve_user_product_access()

  @doc """
  Returns the supported persisted product tiers.
  """
  def product_tiers, do: @product_tiers

  @doc """
  Returns the persisted product tier and derived capabilities for the given user or scope.
  """
  def product_access(%Scope{user: %User{} = user}), do: product_access(user)

  def product_access(%User{} = user) do
    tier = normalize_product_tier(user.product_tier)
    %{tier: tier, capabilities: Map.fetch!(@product_tier_capabilities, tier)}
  end

  def product_access(_subject), do: %{tier: @default_product_tier, capabilities: []}

  @doc """
  Returns the persisted product tier for the given user or scope.
  """
  def product_tier(subject), do: product_access(subject).tier

  @doc """
  Returns whether the given user or scope currently has the requested product capability.
  """
  def has_product_capability?(subject, capability) when is_atom(capability) do
    capability in product_access(subject).capabilities
  end

  @doc """
  Compatibility helper for the current premium analytics surface.
  """
  def analytics_access?(subject), do: has_product_capability?(subject, :analytics)

  @doc """
  Returns an `%Ecto.Changeset{}` for browser-managed product tier and admin access changes.
  """
  def change_user_product_access(%User{} = user, attrs \\ %{}) do
    user
    |> Ecto.Changeset.cast(attrs, [:product_tier, :is_admin])
    |> Ecto.Changeset.validate_required([:product_tier, :is_admin])
    |> validate_last_internal_admin(user)
  end

  @doc """
  Updates browser-managed product tier and admin access for the given user.
  """
  def update_user_product_access(%User{} = user, attrs) do
    user
    |> change_user_product_access(attrs)
    |> Repo.update()
    |> resolve_user_update_result()
  end

  @doc """
  Promotes the user with the given email to an internal admin.
  """
  def promote_user_to_admin(email) when is_binary(email) do
    update_user_by_email(email, &Ecto.Changeset.change(&1, is_admin: true))
  end

  @doc """
  Sets the persisted product tier for the user with the given email.
  """
  def set_user_product_tier(email, tier) when is_binary(email) do
    update_user_by_email(email, &User.product_tier_changeset(&1, %{product_tier: tier}))
  end

  @doc """
  Grants analytics access to the user with the given email.
  """
  def grant_user_analytics_access(email) when is_binary(email) do
    set_user_product_tier(email, :premium)
  end

  @doc """
  Gets a single user.

  Raises `Ecto.NoResultsError` if the User does not exist.

  ## Examples

      iex> get_user!(123)
      %User{}

      iex> get_user!(456)
      ** (Ecto.NoResultsError)

  """
  def get_user!(id), do: Repo.get!(User, id) |> resolve_user_product_access()

  ## User registration

  @doc """
  Registers a user.

  ## Examples

      iex> register_user(%{field: value})
      {:ok, %User{}}

      iex> register_user(%{field: bad_value})
      {:error, %Ecto.Changeset{}}

  """
  def register_user(attrs) do
    %User{}
    |> User.email_changeset(attrs)
    |> Repo.insert()
    |> resolve_user_update_result()
  end

  @doc """
  Registers and confirms a user from a verified external identity.
  """
  def register_user_from_verified_identity(%{"email" => email}) when is_binary(email) do
    now = DateTime.utc_now(:second)

    %User{}
    |> User.email_changeset(%{email: email})
    |> Ecto.Changeset.put_change(:confirmed_at, now)
    |> Ecto.Changeset.put_change(:last_login_at, now)
    |> Repo.insert()
    |> resolve_user_update_result()
  end

  @doc """
  Sends email access instructions, creating a user first when the email is new.
  """
  def request_magic_link_access(email, magic_link_url_fun)
      when is_binary(email) and is_function(magic_link_url_fun, 1) do
    with normalized_email when is_binary(normalized_email) <- normalize_email(email),
         %User{} = user <- get_or_register_user_by_email(normalized_email),
         {:ok, _email} <- deliver_login_instructions(user, magic_link_url_fun) do
      {:ok, user}
    else
      nil -> {:error, :invalid_email}
      {:error, %Ecto.Changeset{} = changeset} -> {:error, changeset}
      {:error, reason} -> {:error, reason}
    end
  end

  ## Settings

  @doc """
  Checks whether the user is in sudo mode.

  The user is in sudo mode when the last authentication was done no further
  than 20 minutes ago. The limit can be given as second argument in minutes.
  """
  def sudo_mode?(user, minutes \\ -20)

  def sudo_mode?(%User{authenticated_at: ts}, minutes) when is_struct(ts, DateTime) do
    DateTime.after?(ts, DateTime.utc_now() |> DateTime.add(minutes, :minute))
  end

  def sudo_mode?(_user, _minutes), do: false

  @doc """
  Returns an `%Ecto.Changeset{}` for changing the user email.

  See `Grimoire.Accounts.User.email_changeset/3` for a list of supported options.

  ## Examples

      iex> change_user_email(user)
      %Ecto.Changeset{data: %User{}}

  """
  def change_user_email(user, attrs \\ %{}, opts \\ []) do
    User.email_changeset(user, attrs, opts)
  end

  @doc """
  Returns an `%Ecto.Changeset{}` for changing the user's preferred locale.
  """
  def change_user_locale(user, attrs \\ %{}) do
    User.locale_changeset(user, attrs)
  end

  @doc """
  Updates the user's preferred locale.
  """
  def update_user_locale(user, attrs) do
    user
    |> User.locale_changeset(attrs)
    |> Repo.update()
    |> resolve_user_update_result()
  end

  @doc """
  Seeds a user's preferred locale from the browser/request locale when blank.
  """
  def maybe_seed_user_locale(%User{preferred_locale: preferred_locale} = user, locale) do
    case {Localization.normalize_locale(preferred_locale), Localization.normalize_locale(locale)} do
      {nil, seeded_locale} when is_binary(seeded_locale) ->
        case update_user_locale(user, %{preferred_locale: seeded_locale}) do
          {:ok, user} -> user
          {:error, _changeset} -> user
        end

      _ ->
        user
    end
  end

  @doc """
  Updates the user email using the given token.

  If the token matches, the user email is updated and the token is deleted.
  """
  def update_user_email(user, token) do
    context = "change:#{user.email}"

    Repo.transact(fn ->
      with {:ok, query} <- UserToken.verify_change_email_token_query(token, context),
           %UserToken{sent_to: email} <- Repo.one(query),
           {:ok, user} <- Repo.update(User.email_changeset(user, %{email: email})),
           {_count, _result} <-
             Repo.delete_all(from(UserToken, where: [user_id: ^user.id, context: ^context])) do
        {:ok, user}
      else
        _ -> {:error, :transaction_aborted}
      end
    end)
    |> resolve_user_update_result()
  end

  @doc """
  Returns an `%Ecto.Changeset{}` for changing the user password.

  See `Grimoire.Accounts.User.password_changeset/3` for a list of supported options.

  ## Examples

      iex> change_user_password(user)
      %Ecto.Changeset{data: %User{}}

  """
  def change_user_password(user, attrs \\ %{}, opts \\ []) do
    User.password_changeset(user, attrs, opts)
  end

  @doc """
  Updates the user password.

  Returns a tuple with the updated user, as well as a list of expired tokens.

  ## Examples

      iex> update_user_password(user, %{password: ...})
      {:ok, {%User{}, [...]}}

      iex> update_user_password(user, %{password: "too short"})
      {:error, %Ecto.Changeset{}}

  """
  def update_user_password(user, attrs) do
    user
    |> User.password_changeset(attrs)
    |> update_user_and_delete_all_tokens()
    |> resolve_user_and_tokens_update_result()
  end

  ## Session

  @doc """
  Generates a session token.
  """
  def generate_user_session_token(user) do
    {token, user_token} = UserToken.build_session_token(user)
    Repo.insert!(user_token)
    token
  end

  @doc """
  Updates the timestamp used by OIDC `auth_time` semantics after a successful sign-in.
  """
  def mark_user_authenticated(%User{} = user) do
    user
    |> User.login_changeset()
    |> Repo.update!()
    |> resolve_user_product_access()
  end

  @doc """
  Gets the user with the given signed token.

  If the token is valid `{user, token_inserted_at}` is returned, otherwise `nil` is returned.
  """
  def get_user_by_session_token(token) do
    {:ok, query} = UserToken.verify_session_token_query(token)

    case Repo.one(query) do
      {%User{} = user, token_inserted_at} ->
        {resolve_user_product_access(user), token_inserted_at}

      nil ->
        nil
    end
  end

  @doc """
  Gets the user with the given magic link token.
  """
  def get_user_by_magic_link_token(token) do
    with {:ok, query} <- UserToken.verify_magic_link_token_query(token),
         {user, _token} <- Repo.one(query) do
      resolve_user_product_access(user)
    else
      _ -> nil
    end
  end

  @doc """
  Logs the user in by magic link.

  There are three cases to consider:

  1. The user has already confirmed their email. They are logged in
     and the magic link is expired.

  2. The user has not confirmed their email and no password is set.
     In this case, the user gets confirmed, logged in, and all tokens -
     including session ones - are expired. In theory, no other tokens
     exist but we delete all of them for best security practices.

  3. The user has not confirmed their email but a password is set.
     This cannot happen in the default implementation but may be the
     source of security pitfalls. See the "Mixing magic link and password registration" section of
     `mix help phx.gen.auth`.
  """
  def login_user_by_magic_link(token) do
    {:ok, query} = UserToken.verify_magic_link_token_query(token)

    case Repo.one(query) do
      # Prevent session fixation attacks by disallowing magic links for unconfirmed users with password
      {%User{confirmed_at: nil, hashed_password: hash}, _token} when not is_nil(hash) ->
        raise """
        magic link log in is not allowed for unconfirmed users with a password set!

        This cannot happen with the default implementation, which indicates that you
        might have adapted the code to a different use case. Please make sure to read the
        "Mixing magic link and password registration" section of `mix help phx.gen.auth`.
        """

      {%User{confirmed_at: nil} = user, _token} ->
        user
        |> User.confirm_changeset()
        |> update_user_and_delete_all_tokens()
        |> resolve_user_and_tokens_update_result()

      {user, token} ->
        Repo.delete!(token)
        {:ok, {resolve_user_product_access(user), []}}

      nil ->
        {:error, :not_found}
    end
  end

  @doc ~S"""
  Delivers the update email instructions to the given user.

  ## Examples

      iex> deliver_user_update_email_instructions(user, current_email, &url(~p"/users/settings/confirm-email/#{&1}"))
      {:ok, %{to: ..., body: ...}}

  """
  def deliver_user_update_email_instructions(%User{} = user, current_email, update_email_url_fun)
      when is_function(update_email_url_fun, 1) do
    {encoded_token, user_token} = UserToken.build_email_token(user, "change:#{current_email}")

    Repo.insert!(user_token)
    UserNotifier.deliver_update_email_instructions(user, update_email_url_fun.(encoded_token))
  end

  @doc """
  Delivers the magic link login instructions to the given user.
  """
  def deliver_login_instructions(%User{} = user, magic_link_url_fun)
      when is_function(magic_link_url_fun, 1) do
    {encoded_token, user_token} = UserToken.build_email_token(user, "login")
    Repo.insert!(user_token)
    UserNotifier.deliver_login_instructions(user, magic_link_url_fun.(encoded_token))
  end

  @doc """
  Delivers instructions to approve linking an external identity to an existing account.
  """
  def deliver_external_identity_link_instructions(
        %User{} = user,
        provider_label,
        attrs,
        confirm_link_url_fun
      )
      when is_binary(provider_label) and is_function(confirm_link_url_fun, 1) do
    {encoded_token, user_token} = UserToken.build_external_identity_link_token(user, attrs)
    Repo.insert!(user_token)

    UserNotifier.deliver_external_identity_link_instructions(
      user,
      provider_label,
      confirm_link_url_fun.(encoded_token)
    )
  end

  @doc """
  Confirms a pending external identity merge and links it to the target account.
  """
  def confirm_external_identity_link(token) when is_binary(token) do
    with {:ok, query, payload} <- UserToken.verify_external_identity_link_token_query(token),
         {user, user_token} <- Repo.one(query) do
      Repo.transact(fn ->
        user = confirm_user_if_needed(user)
        identity = reconcile_external_identity_link(user, external_identity_link_attrs(payload))

        Repo.delete!(user_token)
        {:ok, {user, identity}}
      end)
      |> resolve_user_and_identity_update_result()
    else
      nil -> {:error, :not_found}
      :error -> {:error, :not_found}
      {:error, reason} -> {:error, reason}
    end
  end

  @doc """
  Deletes the signed token with the given context.
  """
  def delete_user_session_token(token) do
    Repo.delete_all(from(UserToken, where: [token: ^token, context: "session"]))
    :ok
  end

  ## Token helper

  defp update_user_and_delete_all_tokens(changeset) do
    Repo.transact(fn ->
      with {:ok, user} <- Repo.update(changeset) do
        tokens_to_expire = Repo.all_by(UserToken, user_id: user.id)

        Repo.delete_all(from(t in UserToken, where: t.id in ^Enum.map(tokens_to_expire, & &1.id)))

        {:ok, {user, tokens_to_expire}}
      end
    end)
  end

  ## External identities

  @doc """
  Returns the linked external identities for the current user.
  """
  def list_external_identities(%Scope{} = scope) do
    ExternalIdentity
    |> where([identity], identity.user_id == ^scope.user.id)
    |> order_by([identity], asc: identity.provider, asc: identity.inserted_at)
    |> Repo.all()
  end

  @doc """
  Gets a linked identity by provider for the given user.
  """
  def get_external_identity_by_provider(%User{id: user_id}, provider) when is_binary(provider) do
    Repo.get_by(ExternalIdentity, user_id: user_id, provider: provider)
  end

  def get_external_identity_by_provider(%Scope{user: %User{} = user}, provider) do
    get_external_identity_by_provider(user, provider)
  end

  @doc """
  Gets a linked identity owned by the authenticated scope.
  """
  def get_external_identity!(%Scope{} = scope, id) do
    Repo.get_by!(ExternalIdentity, id: id, user_id: scope.user.id)
  end

  @doc """
  Finds a linked identity by issuer and subject and preloads its owner.
  """
  def get_external_identity_by_issuer_and_subject(issuer, subject)
      when is_binary(issuer) and is_binary(subject) do
    case Repo.get_by(ExternalIdentity, issuer: issuer, subject: subject) do
      nil -> nil
      identity -> Repo.preload(identity, :user)
    end
  end

  @doc """
  Creates a new linked identity for the given user.
  """
  def link_external_identity(%User{} = user, attrs) do
    %ExternalIdentity{}
    |> ExternalIdentity.link_changeset(
      user,
      Map.put_new(Map.new(attrs), :last_used_at, DateTime.utc_now(:second))
    )
    |> Repo.insert()
  end

  @doc """
  Updates an existing linked identity with the latest claims observed from the provider.
  """
  def touch_external_identity(%ExternalIdentity{} = identity, attrs) do
    identity
    |> ExternalIdentity.touch_changeset(
      attrs
      |> Map.new()
      |> Map.put_new(:last_used_at, DateTime.utc_now(:second))
    )
    |> Repo.update()
  end

  @doc """
  Compatibility wrapper for scope-owned identity creation.
  """
  def create_external_identity(%Scope{user: %User{} = user}, attrs) do
    link_external_identity(user, attrs)
  end

  @doc """
  Compatibility wrapper for scope-owned identity updates.
  """
  def update_external_identity(%Scope{} = scope, %ExternalIdentity{} = identity, attrs) do
    true = identity.user_id == scope.user.id
    touch_external_identity(identity, attrs)
  end

  @doc """
  Provisions a brand-new user from an external identity only when the email is verified
  and does not collide with an existing local account.
  """
  def provision_user_from_external_identity(attrs) do
    attrs = Map.new(attrs)

    with email when is_binary(email) <- normalize_email(attrs["email"] || attrs[:email]),
         true <- truthy?(attrs["email_verified"] || attrs[:email_verified]),
         nil <- get_user_by_email(email),
         {:ok, %User{} = user} <- register_user_from_verified_identity(%{"email" => email}),
         {:ok, %ExternalIdentity{} = identity} <-
           link_external_identity(user, Map.put(attrs, :email, email)) do
      {:ok, resolve_user_product_access(user), identity}
    else
      nil -> {:error, :email_missing}
      false -> {:error, :email_not_verified}
      %User{} -> {:error, :existing_user_requires_link}
      {:error, %Ecto.Changeset{} = changeset} -> {:error, changeset}
      {:error, reason} -> {:error, reason}
    end
  end

  @doc """
  Removes a linked identity owned by the given user.
  """
  def unlink_external_identity(%User{} = user, provider) when is_binary(provider) do
    case get_external_identity_by_provider(user, provider) do
      %ExternalIdentity{} = identity -> unlink_external_identity(user, identity)
      nil -> {:error, :not_found}
    end
  end

  def unlink_external_identity(%User{} = user, %ExternalIdentity{} = identity) do
    cond do
      identity.user_id != user.id ->
        {:error, :not_found}

      can_unlink_external_identity?(user, identity) ->
        Repo.delete(identity)

      true ->
        {:error, :last_sign_in_method}
    end
  end

  @doc """
  Compatibility wrapper for deleting a linked identity from an authenticated scope.
  """
  def delete_external_identity(%Scope{} = scope, %ExternalIdentity{} = identity) do
    true = identity.user_id == scope.user.id
    unlink_external_identity(scope.user, identity)
  end

  @doc """
  Returns whether the user can safely unlink the given identity.
  """
  def can_unlink_external_identity?(%User{} = user, %ExternalIdentity{}) do
    not is_nil(user.confirmed_at) or
      ExternalIdentity
      |> where([identity], identity.user_id == ^user.id)
      |> Repo.aggregate(:count, :id) > 1
  end

  @doc """
  Returns a changeset for a linked identity owned by the current scope.
  """
  def change_external_identity(%Scope{} = scope, %ExternalIdentity{} = identity, attrs \\ %{}) do
    true = identity.user_id == scope.user.id
    ExternalIdentity.changeset(identity, attrs, scope)
  end

  defp update_user_by_email(email, update_fun)
       when is_binary(email) and is_function(update_fun, 1) do
    case normalize_email(email) do
      nil ->
        {:error, :not_found}

      normalized_email ->
        case Repo.get_by(User, email: normalized_email) do
          %User{} = user ->
            user
            |> update_fun.()
            |> Repo.update()
            |> resolve_user_update_result()

          nil ->
            {:error, :not_found}
        end
    end
  end

  defp validate_last_internal_admin(changeset, %User{is_admin: true, id: user_id}) do
    case Ecto.Changeset.fetch_change(changeset, :is_admin) do
      {:ok, false} ->
        if last_internal_admin?(user_id) do
          Ecto.Changeset.add_error(
            changeset,
            :is_admin,
            "must leave at least one internal admin in the system"
          )
        else
          changeset
        end

      _ ->
        changeset
    end
  end

  defp validate_last_internal_admin(changeset, _user), do: changeset

  defp last_internal_admin?(user_id) do
    not Repo.exists?(
      from(user in User,
        where: user.is_admin == true and user.id != ^user_id
      )
    )
  end

  defp resolve_user_update_result({:ok, %User{} = user}) do
    {:ok, resolve_user_product_access(user)}
  end

  defp resolve_user_update_result(other), do: other

  defp resolve_user_and_tokens_update_result({:ok, {%User{} = user, tokens}}) do
    {:ok, {resolve_user_product_access(user), tokens}}
  end

  defp resolve_user_and_tokens_update_result(other), do: other

  defp resolve_user_and_identity_update_result({:ok, {%User{} = user, identity}}) do
    {:ok, {resolve_user_product_access(user), identity}}
  end

  defp resolve_user_and_identity_update_result(other), do: other

  defp resolve_user_product_access(%User{} = user) do
    Map.put(user, :analytics_access, analytics_access?(user))
  end

  defp resolve_user_product_access(other), do: other

  defp normalize_product_tier(tier) when tier in @product_tiers, do: tier
  defp normalize_product_tier(_tier), do: @default_product_tier

  defp truthy?(value) when value in [true, "true", "TRUE", 1, "1"], do: true
  defp truthy?(_value), do: false

  defp get_or_register_user_by_email(email) do
    case get_user_by_email(email) do
      %User{} = user ->
        user

      nil ->
        case register_user(%{email: email}) do
          {:ok, %User{} = user} -> user
          {:error, %Ecto.Changeset{}} -> get_user_by_email(email)
        end
    end
  end

  defp confirm_user_if_needed(%User{confirmed_at: nil} = user) do
    user
    |> User.confirm_changeset()
    |> Repo.update!()
  end

  defp confirm_user_if_needed(%User{} = user), do: user

  defp reconcile_external_identity_link(%User{} = user, attrs) do
    case get_external_identity_by_issuer_and_subject(attrs[:issuer], attrs[:subject]) do
      nil ->
        persist_external_identity_link(user, attrs)

      %ExternalIdentity{user_id: user_id} = identity when user_id == user.id ->
        persist_external_identity_touch(identity, attrs)

      %ExternalIdentity{} ->
        Repo.rollback(:identity_already_linked)
    end
  end

  defp persist_external_identity_link(%User{} = user, attrs) do
    case link_external_identity(user, attrs) do
      {:ok, %ExternalIdentity{} = identity} -> identity
      {:error, %Ecto.Changeset{} = changeset} -> Repo.rollback(changeset)
    end
  end

  defp persist_external_identity_touch(%ExternalIdentity{} = identity, attrs) do
    case touch_external_identity(identity, attrs) do
      {:ok, %ExternalIdentity{} = identity} -> identity
      {:error, %Ecto.Changeset{} = changeset} -> Repo.rollback(changeset)
    end
  end

  defp external_identity_link_attrs(payload) do
    %{
      provider: payload["provider"],
      issuer: payload["issuer"],
      subject: payload["subject"],
      email: normalize_email(payload["email"]),
      email_verified: truthy?(payload["email_verified"]),
      last_used_at: DateTime.utc_now(:second)
    }
  end

  defp normalize_email(email) when is_binary(email) do
    email
    |> String.trim()
    |> String.downcase()
    |> case do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_email(_email), do: nil
end
