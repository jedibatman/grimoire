defmodule Grimoire.AccountsTest do
  use Grimoire.DataCase

  alias Grimoire.Accounts

  import Grimoire.AccountsFixtures
  alias Grimoire.Accounts.{Scope, User, UserToken}
  alias Mix.Shell.Process
  alias Mix.Tasks.Users.GrantAnalytics

  describe "get_user_by_email/1" do
    test "does not return the user if the email does not exist" do
      refute Accounts.get_user_by_email("unknown@example.com")
    end

    test "returns the user if the email exists" do
      %{id: id} = user = user_fixture()
      assert %User{id: ^id} = Accounts.get_user_by_email(user.email)
    end

    test "normalizes email casing and surrounding whitespace" do
      %{id: id} = user = user_fixture()
      assert %User{id: ^id} = Accounts.get_user_by_email("  #{String.upcase(user.email)}  ")
    end
  end

  describe "get_user_by_email_and_password/2" do
    test "does not return the user if the email does not exist" do
      refute Accounts.get_user_by_email_and_password("unknown@example.com", "hello world!")
    end

    test "does not return the user if the password is not valid" do
      user = user_fixture() |> set_password()
      refute Accounts.get_user_by_email_and_password(user.email, "invalid")
    end

    test "returns the user if the email and password are valid" do
      %{id: id} = user = user_fixture() |> set_password()

      assert %User{id: ^id} =
               Accounts.get_user_by_email_and_password(user.email, valid_user_password())
    end

    test "normalizes email casing and surrounding whitespace" do
      %{id: id} = user = user_fixture() |> set_password()

      assert %User{id: ^id} =
               Accounts.get_user_by_email_and_password(
                 "  #{String.upcase(user.email)}  ",
                 valid_user_password()
               )
    end
  end

  describe "get_user!/1" do
    test "raises if id is invalid" do
      assert_raise Ecto.NoResultsError, fn ->
        Accounts.get_user!("11111111-1111-1111-1111-111111111111")
      end
    end

    test "returns the user with the given id" do
      %{id: id} = user = user_fixture()
      assert %User{id: ^id} = Accounts.get_user!(user.id)
    end
  end

  describe "register_user/1" do
    test "requires email to be set" do
      {:error, changeset} = Accounts.register_user(%{})

      assert %{email: ["can't be blank"]} = errors_on(changeset)
    end

    test "validates email when given" do
      {:error, changeset} = Accounts.register_user(%{email: "not valid"})

      assert %{email: ["must have the @ sign and no spaces"]} = errors_on(changeset)
    end

    test "validates maximum values for email for security" do
      too_long = String.duplicate("db", 100)
      {:error, changeset} = Accounts.register_user(%{email: too_long})
      assert "should be at most 160 character(s)" in errors_on(changeset).email
    end

    test "validates email uniqueness" do
      %{email: email} = user_fixture()
      {:error, changeset} = Accounts.register_user(%{email: email})
      assert "has already been taken" in errors_on(changeset).email

      # Now try with the uppercased email too, to check that email case is ignored.
      {:error, changeset} = Accounts.register_user(%{email: String.upcase(email)})
      assert "has already been taken" in errors_on(changeset).email
    end

    test "registers users without password" do
      email = unique_user_email()
      {:ok, user} = Accounts.register_user(valid_user_attributes(email: email))
      assert user.email == email
      assert is_nil(user.hashed_password)
      assert is_nil(user.confirmed_at)
      assert is_nil(user.password)
    end

    test "defaults product access to the free tier" do
      {:ok, user} = Accounts.register_user(valid_user_attributes())

      assert user.product_tier == :free
      refute user.analytics_access
      assert Repo.get!(User, user.id).product_tier == :free
      assert Accounts.product_access(user) == %{tier: :free, capabilities: []}
    end
  end

  describe "product access helpers" do
    test "advertise the supported tiers and resolve capabilities for users and scopes" do
      user = analytics_user_fixture()

      assert Enum.sort(Accounts.product_tiers()) == [:free, :premium]
      assert Accounts.product_access(user) == %{tier: :premium, capabilities: [:analytics]}
      assert Accounts.product_tier(user) == :premium
      assert Accounts.product_tier(Scope.for_user(user)) == :premium
      assert Accounts.analytics_access?(user)
      assert Accounts.analytics_access?(Scope.for_user(user))
      assert Accounts.has_product_capability?(user, :analytics)
      refute Accounts.has_product_capability?(user, :something_else)
    end
  end

  describe "update_user_product_access/2" do
    test "updates product tier and admin state together" do
      user = user_fixture()

      assert {:ok, updated_user} =
               Accounts.update_user_product_access(user, %{product_tier: :premium, is_admin: true})

      assert updated_user.product_tier == :premium
      assert updated_user.analytics_access
      assert updated_user.is_admin

      reloaded_user = Repo.get!(User, user.id)
      assert reloaded_user.product_tier == :premium
      assert reloaded_user.is_admin
    end

    test "rejects removing the last internal admin" do
      admin_user = user_fixture(%{is_admin: true})

      assert {:error, changeset} =
               Accounts.update_user_product_access(admin_user, %{
                 product_tier: :free,
                 is_admin: false
               })

      assert "must leave at least one internal admin in the system" in errors_on(changeset).is_admin

      reloaded_admin_user = Repo.get!(User, admin_user.id)
      assert reloaded_admin_user.product_tier == :free
      assert reloaded_admin_user.is_admin
    end

    test "allows demoting an admin when another admin remains" do
      user_fixture(%{is_admin: true})
      demoted_user = analytics_user_fixture(%{is_admin: true})

      assert {:ok, updated_user} =
               Accounts.update_user_product_access(demoted_user, %{
                 product_tier: :free,
                 is_admin: false
               })

      assert updated_user.product_tier == :free
      refute updated_user.analytics_access
      refute updated_user.is_admin
    end
  end

  describe "set_user_product_tier/2" do
    test "updates product access by normalized email" do
      user = user_fixture()

      assert {:ok, updated_user} =
               Accounts.set_user_product_tier("  #{String.upcase(user.email)}  ", :premium)

      assert updated_user.product_tier == :premium
      assert updated_user.analytics_access
      assert Repo.get!(User, user.id).product_tier == :premium
    end

    test "can return a premium user to the free tier" do
      user = analytics_user_fixture()

      assert {:ok, updated_user} = Accounts.set_user_product_tier(user.email, :free)

      assert updated_user.product_tier == :free
      refute updated_user.analytics_access
      assert Repo.get!(User, user.id).product_tier == :free
    end

    test "returns not_found for blank email without mutating the user" do
      user = user_fixture()

      assert {:error, :not_found} = Accounts.set_user_product_tier("   ", :premium)
      assert Repo.get!(User, user.id).product_tier == :free
    end

    test "returns not_found for unknown users without mutating existing rows" do
      user = user_fixture()

      assert {:error, :not_found} =
               Accounts.set_user_product_tier("missing@example.com", :premium)

      assert Repo.get!(User, user.id).product_tier == :free
    end

    test "rejects unsupported tiers" do
      user = user_fixture()

      assert {:error, changeset} = Accounts.set_user_product_tier(user.email, :enterprise)
      assert "is invalid" in errors_on(changeset).product_tier
      assert Repo.get!(User, user.id).product_tier == :free
    end
  end

  describe "grant_user_analytics_access/1" do
    test "grants analytics access by normalized email" do
      user = user_fixture()

      assert {:ok, granted_user} =
               Accounts.grant_user_analytics_access("  #{String.upcase(user.email)}  ")

      assert granted_user.product_tier == :premium
      assert granted_user.analytics_access
      assert Repo.get!(User, user.id).product_tier == :premium
    end

    test "returns not_found for blank email without mutating the user" do
      user = user_fixture()

      assert {:error, :not_found} = Accounts.grant_user_analytics_access("   ")
      assert Repo.get!(User, user.id).product_tier == :free
    end

    test "returns not_found for unknown users without mutating existing rows" do
      user = user_fixture()

      assert {:error, :not_found} =
               Accounts.grant_user_analytics_access("missing@example.com")

      assert Repo.get!(User, user.id).product_tier == :free
    end

    test "is idempotent for already-entitled users" do
      user = analytics_user_fixture()

      assert {:ok, granted_user} = Accounts.grant_user_analytics_access(user.email)

      assert granted_user.product_tier == :premium
      assert granted_user.analytics_access
      assert Repo.get!(User, user.id).product_tier == :premium
    end
  end

  describe "accounts fixtures" do
    test "can build both free and entitled users" do
      free_user = user_fixture()
      entitled_user = analytics_user_fixture()

      assert free_user.product_tier == :free
      refute free_user.analytics_access
      assert entitled_user.product_tier == :premium
      assert entitled_user.analytics_access
      assert Repo.get!(User, free_user.id).product_tier == :free
      assert Repo.get!(User, entitled_user.id).product_tier == :premium
    end
  end

  describe "Mix.Tasks.Users.GrantAnalytics" do
    setup do
      shell = Mix.shell()
      Mix.shell(Process)
      on_exit(fn -> Mix.shell(shell) end)
      :ok
    end

    test "grants analytics access from a single normalized email argument" do
      user = user_fixture()
      message = "Granted analytics access to #{user.email}."

      GrantAnalytics.run([String.upcase(user.email)])

      assert_received {:mix_shell, :info, [^message]}
      assert Repo.get!(User, user.id).product_tier == :premium
      assert Accounts.has_product_capability?(Accounts.get_user!(user.id), :analytics)
    end

    test "raises usage guidance when the email argument is missing" do
      assert_raise Mix.Error, "Usage: mix users.grant_analytics EMAIL", fn ->
        GrantAnalytics.run([])
      end
    end

    test "raises usage guidance when extra arguments are provided" do
      assert_raise Mix.Error, "Usage: mix users.grant_analytics EMAIL", fn ->
        GrantAnalytics.run(["one@example.com", "two@example.com"])
      end
    end
  end

  describe "sudo_mode?/2" do
    test "validates the authenticated_at time" do
      now = DateTime.utc_now()

      assert Accounts.sudo_mode?(%User{authenticated_at: DateTime.utc_now()})
      assert Accounts.sudo_mode?(%User{authenticated_at: DateTime.add(now, -19, :minute)})
      refute Accounts.sudo_mode?(%User{authenticated_at: DateTime.add(now, -21, :minute)})

      # minute override
      refute Accounts.sudo_mode?(
               %User{authenticated_at: DateTime.add(now, -11, :minute)},
               -10
             )

      # not authenticated
      refute Accounts.sudo_mode?(%User{})
    end
  end

  describe "change_user_email/3" do
    test "returns a user changeset" do
      assert %Ecto.Changeset{} = changeset = Accounts.change_user_email(%User{})
      assert changeset.required == [:email]
    end
  end

  describe "locale preferences" do
    test "returns a locale changeset" do
      changeset = Accounts.change_user_locale(%User{}, %{preferred_locale: "en-US"})
      assert changeset.valid?
    end

    test "validates supported locales" do
      changeset = Accounts.change_user_locale(%User{}, %{preferred_locale: "fr-FR"})
      refute changeset.valid?
      assert "is invalid" in errors_on(changeset).preferred_locale
    end

    test "updates the user's preferred locale" do
      user = user_fixture()
      assert {:ok, updated_user} = Accounts.update_user_locale(user, %{preferred_locale: "en-GB"})
      assert updated_user.preferred_locale == "en-GB"
    end

    test "seeds the preferred locale only when blank" do
      user = user_fixture()
      seeded_user = Accounts.maybe_seed_user_locale(user, "en-GB")
      assert seeded_user.preferred_locale == "en-GB"

      assert {:ok, updated_user} =
               Accounts.update_user_locale(seeded_user, %{preferred_locale: "en-US"})

      assert Accounts.maybe_seed_user_locale(updated_user, "en-GB").preferred_locale == "en-US"
    end
  end

  describe "deliver_user_update_email_instructions/3" do
    setup do
      %{user: user_fixture()}
    end

    test "sends token through notification", %{user: user} do
      token =
        extract_user_token(fn url ->
          Accounts.deliver_user_update_email_instructions(user, "current@example.com", url)
        end)

      {:ok, token} = Base.url_decode64(token, padding: false)
      assert user_token = Repo.get_by(UserToken, token: :crypto.hash(:sha256, token))
      assert user_token.user_id == user.id
      assert user_token.sent_to == user.email
      assert user_token.context == "change:current@example.com"
    end
  end

  describe "update_user_email/2" do
    setup do
      user = unconfirmed_user_fixture()
      email = unique_user_email()

      token =
        extract_user_token(fn url ->
          Accounts.deliver_user_update_email_instructions(%{user | email: email}, user.email, url)
        end)

      %{user: user, token: token, email: email}
    end

    test "updates the email with a valid token", %{user: user, token: token, email: email} do
      assert {:ok, %{email: ^email}} = Accounts.update_user_email(user, token)
      changed_user = Repo.get!(User, user.id)
      assert changed_user.email != user.email
      assert changed_user.email == email
      refute Repo.get_by(UserToken, user_id: user.id)
    end

    test "does not update email with invalid token", %{user: user} do
      assert Accounts.update_user_email(user, "oops") ==
               {:error, :transaction_aborted}

      assert Repo.get!(User, user.id).email == user.email
      assert Repo.get_by(UserToken, user_id: user.id)
    end

    test "does not update email if user email changed", %{user: user, token: token} do
      assert Accounts.update_user_email(%{user | email: "current@example.com"}, token) ==
               {:error, :transaction_aborted}

      assert Repo.get!(User, user.id).email == user.email
      assert Repo.get_by(UserToken, user_id: user.id)
    end

    test "does not update email if token expired", %{user: user, token: token} do
      {1, nil} = Repo.update_all(UserToken, set: [inserted_at: ~N[2020-01-01 00:00:00]])

      assert Accounts.update_user_email(user, token) ==
               {:error, :transaction_aborted}

      assert Repo.get!(User, user.id).email == user.email
      assert Repo.get_by(UserToken, user_id: user.id)
    end
  end

  describe "change_user_password/3" do
    test "returns a user changeset" do
      assert %Ecto.Changeset{} = changeset = Accounts.change_user_password(%User{})
      assert changeset.required == [:password]
    end

    test "allows fields to be set" do
      changeset =
        Accounts.change_user_password(
          %User{},
          %{
            "password" => "new valid password"
          },
          hash_password: false
        )

      assert changeset.valid?
      assert get_change(changeset, :password) == "new valid password"
      assert is_nil(get_change(changeset, :hashed_password))
    end
  end

  describe "update_user_password/2" do
    setup do
      %{user: user_fixture()}
    end

    test "validates password", %{user: user} do
      {:error, changeset} =
        Accounts.update_user_password(user, %{
          password: "not valid",
          password_confirmation: "another"
        })

      assert %{
               password: ["should be at least 12 character(s)"],
               password_confirmation: ["does not match password"]
             } = errors_on(changeset)
    end

    test "validates maximum values for password for security", %{user: user} do
      too_long = String.duplicate("db", 100)

      {:error, changeset} =
        Accounts.update_user_password(user, %{password: too_long})

      assert "should be at most 72 character(s)" in errors_on(changeset).password
    end

    test "updates the password", %{user: user} do
      {:ok, {user, expired_tokens}} =
        Accounts.update_user_password(user, %{
          password: "new valid password"
        })

      assert expired_tokens == []
      assert is_nil(user.password)
      assert Accounts.get_user_by_email_and_password(user.email, "new valid password")
    end

    test "deletes all tokens for the given user", %{user: user} do
      _ = Accounts.generate_user_session_token(user)

      {:ok, {_, _}} =
        Accounts.update_user_password(user, %{
          password: "new valid password"
        })

      refute Repo.get_by(UserToken, user_id: user.id)
    end
  end

  describe "generate_user_session_token/1" do
    setup do
      %{user: user_fixture()}
    end

    test "generates a token", %{user: user} do
      token = Accounts.generate_user_session_token(user)
      assert user_token = Repo.get_by(UserToken, token: token)
      assert user_token.context == "session"
      assert user_token.authenticated_at != nil

      # Creating the same token for another user should fail
      assert_raise Ecto.ConstraintError, fn ->
        Repo.insert!(%UserToken{
          token: user_token.token,
          user_id: user_fixture().id,
          context: "session"
        })
      end
    end

    test "duplicates the authenticated_at of given user in new token", %{user: user} do
      user = %{user | authenticated_at: DateTime.add(DateTime.utc_now(:second), -3600)}
      token = Accounts.generate_user_session_token(user)
      assert user_token = Repo.get_by(UserToken, token: token)
      assert user_token.authenticated_at == user.authenticated_at
      assert DateTime.compare(user_token.inserted_at, user.authenticated_at) == :gt
    end
  end

  describe "get_user_by_session_token/1" do
    setup do
      user = user_fixture()
      token = Accounts.generate_user_session_token(user)
      %{user: user, token: token}
    end

    test "returns user by token", %{user: user, token: token} do
      assert {session_user, token_inserted_at} = Accounts.get_user_by_session_token(token)
      assert session_user.id == user.id
      assert session_user.authenticated_at != nil
      assert token_inserted_at != nil
    end

    test "hydrates compatibility analytics access from the persisted product tier" do
      user = analytics_user_fixture()
      token = Accounts.generate_user_session_token(user)

      assert {session_user, _token_inserted_at} = Accounts.get_user_by_session_token(token)
      assert session_user.product_tier == :premium
      assert session_user.analytics_access
      assert Accounts.analytics_access?(session_user)
    end

    test "does not return user for invalid token" do
      refute Accounts.get_user_by_session_token("oops")
    end

    test "does not return user for expired token", %{token: token} do
      dt = ~N[2020-01-01 00:00:00]
      {1, nil} = Repo.update_all(UserToken, set: [inserted_at: dt, authenticated_at: dt])
      refute Accounts.get_user_by_session_token(token)
    end
  end

  describe "get_user_by_magic_link_token/1" do
    setup do
      user = user_fixture()
      {encoded_token, _hashed_token} = generate_user_magic_link_token(user)
      %{user: user, token: encoded_token}
    end

    test "returns user by token", %{user: user, token: token} do
      assert session_user = Accounts.get_user_by_magic_link_token(token)
      assert session_user.id == user.id
    end

    test "does not return user for invalid token" do
      refute Accounts.get_user_by_magic_link_token("oops")
    end

    test "does not return user for expired token", %{token: token} do
      {1, nil} = Repo.update_all(UserToken, set: [inserted_at: ~N[2020-01-01 00:00:00]])
      refute Accounts.get_user_by_magic_link_token(token)
    end
  end

  describe "login_user_by_magic_link/1" do
    test "confirms user and expires tokens" do
      user = unconfirmed_user_fixture()
      refute user.confirmed_at
      {encoded_token, hashed_token} = generate_user_magic_link_token(user)

      assert {:ok, {user, [%{token: ^hashed_token}]}} =
               Accounts.login_user_by_magic_link(encoded_token)

      assert user.confirmed_at
    end

    test "returns user and (deleted) token for confirmed user" do
      user = user_fixture()
      assert user.confirmed_at
      {encoded_token, _hashed_token} = generate_user_magic_link_token(user)
      assert {:ok, {^user, []}} = Accounts.login_user_by_magic_link(encoded_token)
      # one time use only
      assert {:error, :not_found} = Accounts.login_user_by_magic_link(encoded_token)
    end

    test "raises when unconfirmed user has password set" do
      user = unconfirmed_user_fixture()
      {1, nil} = Repo.update_all(User, set: [hashed_password: "hashed"])
      {encoded_token, _hashed_token} = generate_user_magic_link_token(user)

      assert_raise RuntimeError, ~r/magic link log in is not allowed/, fn ->
        Accounts.login_user_by_magic_link(encoded_token)
      end
    end
  end

  describe "delete_user_session_token/1" do
    test "deletes the token" do
      user = user_fixture()
      token = Accounts.generate_user_session_token(user)
      assert Accounts.delete_user_session_token(token) == :ok
      refute Accounts.get_user_by_session_token(token)
    end
  end

  describe "deliver_login_instructions/2" do
    setup do
      %{user: unconfirmed_user_fixture()}
    end

    test "sends token through notification", %{user: user} do
      token =
        extract_user_token(fn url ->
          Accounts.deliver_login_instructions(user, url)
        end)

      {:ok, token} = Base.url_decode64(token, padding: false)
      assert user_token = Repo.get_by(UserToken, token: :crypto.hash(:sha256, token))
      assert user_token.user_id == user.id
      assert user_token.sent_to == user.email
      assert user_token.context == "login"
    end
  end

  describe "request_magic_link_access/2" do
    test "creates a new user and sends login instructions" do
      email = unique_user_email()

      assert {:ok, %User{} = user} =
               Accounts.request_magic_link_access(email, &"https://example.test/log-in/#{&1}")

      assert user.email == email
      assert Repo.get_by!(UserToken, user_id: user.id, context: "login")
    end

    test "reuses an existing user and sends login instructions" do
      user = user_fixture()

      assert {:ok, %User{id: user_id}} =
               Accounts.request_magic_link_access(
                 String.upcase(user.email),
                 &"https://example.test/log-in/#{&1}"
               )

      assert user_id == user.id

      assert Repo.aggregate(
               from(t in UserToken, where: t.user_id == ^user.id and t.context == "login"),
               :count,
               :id
             ) == 1
    end

    test "rejects invalid email input" do
      assert {:error, :invalid_email} =
               Accounts.request_magic_link_access(
                 "not valid",
                 &"https://example.test/log-in/#{&1}"
               )
    end
  end

  describe "confirm_external_identity_link/1" do
    test "links the identity, confirms the user, and expires the token" do
      user = unconfirmed_user_fixture()

      token =
        extract_user_token(fn url ->
          Accounts.deliver_external_identity_link_instructions(
            user,
            "Example OIDC",
            %{
              provider: "example",
              issuer: "https://issuer.example.test",
              subject: "subject-123",
              email: user.email,
              email_verified: true
            },
            url
          )
        end)

      assert {:ok, {confirmed_user, identity}} = Accounts.confirm_external_identity_link(token)
      assert confirmed_user.id == user.id
      assert confirmed_user.confirmed_at
      assert identity.user_id == user.id
      assert identity.provider == "example"
      assert identity.subject == "subject-123"
      assert identity.email == user.email
      assert {:error, :not_found} = Accounts.confirm_external_identity_link(token)
    end

    test "rejects a confirmation when the identity is already linked elsewhere" do
      user = user_fixture()
      other_user = user_fixture()

      external_identity_fixture(user_scope_fixture(other_user), %{
        provider: "example",
        issuer: "https://issuer.example.test",
        subject: "subject-456",
        email: other_user.email
      })

      token =
        extract_user_token(fn url ->
          Accounts.deliver_external_identity_link_instructions(
            user,
            "Example OIDC",
            %{
              provider: "example",
              issuer: "https://issuer.example.test",
              subject: "subject-456",
              email: user.email,
              email_verified: true
            },
            url
          )
        end)

      assert {:error, :identity_already_linked} = Accounts.confirm_external_identity_link(token)
    end
  end

  describe "inspect/2 for the User module" do
    test "does not include password" do
      refute inspect(%User{password: "123456"}) =~ "password: \"123456\""
    end
  end

  describe "external_identities" do
    alias Grimoire.Accounts.ExternalIdentity

    import Grimoire.AccountsFixtures, only: [user_scope_fixture: 0]
    import Grimoire.AccountsFixtures

    @invalid_attrs %{
      provider: nil,
      issuer: nil,
      subject: nil,
      email: nil,
      email_verified: nil,
      claims: nil,
      last_used_at: nil
    }

    test "list_external_identities/1 returns all scoped external_identities" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      external_identity = external_identity_fixture(scope)
      other_external_identity = external_identity_fixture(other_scope)
      assert Accounts.list_external_identities(scope) == [external_identity]
      assert Accounts.list_external_identities(other_scope) == [other_external_identity]
    end

    test "get_external_identity!/2 returns the external_identity with given id" do
      scope = user_scope_fixture()
      external_identity = external_identity_fixture(scope)
      other_scope = user_scope_fixture()
      assert Accounts.get_external_identity!(scope, external_identity.id) == external_identity

      assert_raise Ecto.NoResultsError, fn ->
        Accounts.get_external_identity!(other_scope, external_identity.id)
      end
    end

    test "create_external_identity/2 with valid data creates a external_identity" do
      valid_attrs = %{
        provider: "some provider",
        issuer: "some issuer",
        subject: "some subject",
        email: "some email",
        email_verified: true,
        claims: %{},
        last_used_at: ~U[2026-03-24 21:22:00Z]
      }

      scope = user_scope_fixture()

      assert {:ok, %ExternalIdentity{} = external_identity} =
               Accounts.create_external_identity(scope, valid_attrs)

      assert external_identity.provider == "some provider"
      assert external_identity.issuer == "some issuer"
      assert external_identity.subject == "some subject"
      assert external_identity.email == "some email"
      assert external_identity.email_verified == true
      assert external_identity.claims == %{}
      assert external_identity.last_used_at == ~U[2026-03-24 21:22:00Z]
      assert external_identity.user_id == scope.user.id
    end

    test "create_external_identity/2 with invalid data returns error changeset" do
      scope = user_scope_fixture()

      assert {:error, %Ecto.Changeset{}} =
               Accounts.create_external_identity(scope, @invalid_attrs)
    end

    test "update_external_identity/3 with valid data updates the external_identity" do
      scope = user_scope_fixture()
      external_identity = external_identity_fixture(scope)

      update_attrs = %{
        provider: "some updated provider",
        issuer: "some updated issuer",
        subject: "some updated subject",
        email: "some updated email",
        email_verified: false,
        claims: %{},
        last_used_at: ~U[2026-03-25 21:22:00Z]
      }

      assert {:ok, %ExternalIdentity{} = external_identity} =
               Accounts.update_external_identity(scope, external_identity, update_attrs)

      assert external_identity.provider == "some updated provider"
      assert external_identity.issuer == "some updated issuer"
      assert external_identity.subject == "some updated subject"
      assert external_identity.email == "some updated email"
      assert external_identity.email_verified == false
      assert external_identity.claims == %{}
      assert external_identity.last_used_at == ~U[2026-03-25 21:22:00Z]
    end

    test "update_external_identity/3 with invalid scope raises" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      external_identity = external_identity_fixture(scope)

      assert_raise MatchError, fn ->
        Accounts.update_external_identity(other_scope, external_identity, %{})
      end
    end

    test "update_external_identity/3 with invalid data returns error changeset" do
      scope = user_scope_fixture()
      external_identity = external_identity_fixture(scope)

      assert {:error, %Ecto.Changeset{}} =
               Accounts.update_external_identity(scope, external_identity, @invalid_attrs)

      assert external_identity == Accounts.get_external_identity!(scope, external_identity.id)
    end

    test "delete_external_identity/2 deletes the external_identity" do
      scope = user_scope_fixture()
      external_identity = external_identity_fixture(scope)

      assert {:ok, %ExternalIdentity{}} =
               Accounts.delete_external_identity(scope, external_identity)

      assert_raise Ecto.NoResultsError, fn ->
        Accounts.get_external_identity!(scope, external_identity.id)
      end
    end

    test "delete_external_identity/2 with invalid scope raises" do
      scope = user_scope_fixture()
      other_scope = user_scope_fixture()
      external_identity = external_identity_fixture(scope)

      assert_raise MatchError, fn ->
        Accounts.delete_external_identity(other_scope, external_identity)
      end
    end

    test "change_external_identity/2 returns a external_identity changeset" do
      scope = user_scope_fixture()
      external_identity = external_identity_fixture(scope)
      assert %Ecto.Changeset{} = Accounts.change_external_identity(scope, external_identity)
    end

    test "provision_user_from_external_identity/1 creates a confirmed user for a verified email" do
      attrs = %{
        provider: "oidc",
        issuer: "https://issuer.example.test",
        subject: "subject-123",
        email: "verified@example.com",
        email_verified: true,
        claims: %{"sub" => "subject-123", "email" => "verified@example.com"},
        last_used_at: DateTime.utc_now(:second)
      }

      assert {:ok, user, identity} = Accounts.provision_user_from_external_identity(attrs)
      assert user.confirmed_at
      assert user.last_login_at
      assert identity.user_id == user.id
      assert identity.email == "verified@example.com"
    end

    test "provision_user_from_external_identity/1 does not auto-link by email" do
      existing_user = user_fixture()

      attrs = %{
        provider: "oidc",
        issuer: "https://issuer.example.test",
        subject: "subject-456",
        email: existing_user.email,
        email_verified: true,
        claims: %{"sub" => "subject-456", "email" => existing_user.email},
        last_used_at: DateTime.utc_now(:second)
      }

      assert {:error, :existing_user_requires_link} =
               Accounts.provision_user_from_external_identity(attrs)
    end

    test "provision_user_from_external_identity/1 rejects unverified emails" do
      attrs = %{
        provider: "oidc",
        issuer: "https://issuer.example.test",
        subject: "subject-789",
        email: "unverified@example.com",
        email_verified: false,
        claims: %{"sub" => "subject-789", "email" => "unverified@example.com"},
        last_used_at: DateTime.utc_now(:second)
      }

      assert {:error, :email_not_verified} = Accounts.provision_user_from_external_identity(attrs)
    end
  end
end
