# Label Bootstrap

## 💡 The purpose

- Use the **same set of labels across multiple  repos**
- Define them _once_ in your **profile repository** and use it as the **source of truth** for other repos
- Easily manage their titles, colours and descriptions
- Update as necessary if needed, review changes and apply

> **NOTE**: If you don't know what a _"profile repository"_ is, it's a special repo located at `githubl.com/{yourname}/{yourname} and it's also used to maintain your profile README.

## 🚀 Try it out

1. Get the application
   - [Download](https://github.com/okisioli/label-bootstrap/releases/) a release for your OS, or
   - Just [run it in your browser](https://okisioli.github.io/label-bootstrap/)
2. Connect your GitHub account
   - On Desktop, if you have the [GitHub CLI](https://cli.github.com/) installed, the app will connect through it
   - Otherwise (and in the browser), you'll need to create a [GitHub access token](https://github.com/settings/tokens/new) with a `repo` scope
3. Add, edit or remove your default labels until satisfied
4. Search for another of your repositories where'd you like to apply / sync the labels
5. Review the diff and apply the changes

### A few notes

✅ Renaming a label in place or changing its color or description **preserves** its assignments to issues and PRs
<br/>
❌ Be sure to **review removals** before applying, as **deleting a label removes it** from existing issues and PRs
