// expect: 5 t=Ashes.Text|Text=Ashes.Text|2000
// A cell consed onto a call's fresh result is reference-counted, and its tuple head, built in the arena,
// is copied into a reference-counted tuple that takes references of its own. The duplicates the arena
// tuple took of the pattern parts `local` and `name` are released behind that copy. The kept list is
// read after 1,000 further allocations.
import Ashes.Collection.List.append as appendList
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Imp =
    | ModuleImport(Str, Maybe(Str))
    | ValueImport(Str, Str)

let leafOf (name: Str) =
    match "."
    |> Ashes.Text.split(name)
    |> Ashes.Collection.List.reverse with
        | leaf :: _rest -> leaf
        | [] -> name

let recursive aliases imports =
    match imports with
        | [] -> []
        | ModuleImport(name, alias) :: rest ->
            let leafEntries =
                let leaf = leafOf(name)
                in
                    if leaf == name
                    then []
                    else [(leaf, name)]
            in
                match alias with
                    | Some(local) ->
                        (local, name) :: appendList(leafEntries)(aliases(rest))
                    | None ->
                        rest
                        |> aliases
                        |> appendList(leafEntries)
        | _ :: rest -> aliases(rest)

let recursive render entries =
    match entries with
        | [] -> ""
        | (alias, target) :: [] -> alias + "=" + target
        | (alias, target) :: rest -> alias + "=" + target + "|" + render(rest)

let importsOf (n: Int) = [ModuleImport("Ashes.Text")(Some("t")), ValueImport("M" + Ashes.Text.fromInt(n))("x")]

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(n
        |> importsOf
        |> aliases))

let kept =
    0
    |> importsOf
    |> aliases

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let total = churn(1000)(0)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + render(kept) + "|" + Ashes.Text.fromInt(total + burned - 1000))
