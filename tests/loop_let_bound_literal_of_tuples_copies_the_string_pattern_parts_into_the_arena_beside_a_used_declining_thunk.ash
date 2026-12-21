// expect: 5 k7=k7!k7|k7!=k7|k7=k7|k7!=k7|k7=k7|m8=m8!m8|m8!=m8|m8=m8|m8!=m8|m8=m8|11000
// A list literal a loop binds with a `let` holds arena tuples. The duplicate such a tuple took of the
// pattern part `name` became a retain nothing released once the loop's list was reference-counted; the
// tuple takes an arena copy of the string instead. The literal is matched, appended twice and its
// parts consed again; the kept list is read after 1,000 further allocations.
import Ashes.Collection.List.append as appendList
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive aliases (names: List(Str)) =
    match names with
        | [] -> []
        | name :: rest ->
            if name == "skip"
            then aliases(rest)
            else
                let leafEntries = [(name + "!", name), (name, name)]
                in
                    match leafEntries with
                        | (alias, target) :: _more ->
                            (target, alias + name) :: appendList(leafEntries)(rest
                            |> aliases
                            |> appendList(leafEntries))
                        | [] -> aliases(rest)

let recursive render entries =
    match entries with
        | [] -> ""
        | (alias, target) :: rest -> alias + "=" + target + "|" + render(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(aliases(["a" + Ashes.Text.fromInt(n), "skip", "b" + Ashes.Text.fromInt(n)])))

let kept = aliases(["k" + Ashes.Text.fromInt(7), "skip", "m" + Ashes.Text.fromInt(8)])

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
|> Ashes.Text.length) + " " + render(kept) + Ashes.Text.fromInt(total + burned))
