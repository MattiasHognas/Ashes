// expect: 5 k7=k7|k7k=k7|m8=m8|m8k=m8| n9!=n9|n9k=n9|skip=skip|e3=x| 9000
// A loop's result cell with a tuple head of pattern-bound parts, consed onto a helper call's result
// (`(name, name) :: keep(name)(self(rest))`): the arena tuple took a duplicate of each part, and the
// copy that normalizes the result takes references of its own, so the duplicates go to owned slots
// the return releases, as they do over a tail matched out of the parameter. One loop passes a
// borrowed list through the helper, one builds a fresh part beside the pattern part. The kept
// result is read after 1,000 further calls and 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let keep (name: Str) (entries: List((Str, Str))) = (name + "k", name) :: entries

let same (entries: List((Str, Str))) = entries

let recursive aliases (names: List(Str)) =
    match names with
        | [] -> []
        | name :: rest ->
            if name == "skip"
            then aliases(rest)
            else
                (name, name) :: keep(name)(aliases(rest))

let recursive beside (extra: List((Str, Str))) (names: List(Str)) =
    match names with
        | [] -> []
        | name :: rest ->
            if name == "skip"
            then beside((name, name) :: extra)(rest)
            else
                (name + "!", name) :: keep(name)(same(extra))

let recursive render entries =
    match entries with
        | [] -> ""
        | (alias, target) :: rest -> alias + "=" + target + "|" + render(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(aliases(["a" + Ashes.Text.fromInt(n), "skip", "b" + Ashes.Text.fromInt(n)])) + Ashes.Collection.List.length(beside([("e" + Ashes.Text.fromInt(n), "x")])(["skip", "c" + Ashes.Text.fromInt(n)])))

let kept = aliases(["k" + Ashes.Text.fromInt(7), "skip", "m" + Ashes.Text.fromInt(8)])

let other = beside([("e" + Ashes.Text.fromInt(3), "x")])(["skip", "n" + Ashes.Text.fromInt(9)])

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
|> Ashes.Text.length) + " " + render(kept) + " " + render(other) + " " + Ashes.Text.fromInt(total + burned))
