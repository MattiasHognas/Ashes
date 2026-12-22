// expect: 5 c=k1|c=m|s=t5|u=v|s=t5|3000
// The generic forwarder of a closure returning a counted list of tuples, beside a used declining thunk.
import Ashes.Collection.List.append as appendList
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let pick f (entries: List((Str, Str))) = f(entries)

let recursive render entries =
    match entries with
        | [] -> ""
        | (a, b) :: rest -> a + "=" + b + "|" + render(rest)

let recursive build (names: List(Str)) =
    match names with
        | [] -> []
        | name :: rest ->
            rest
            |> build
            |> pick(given (extra) -> appendList([("c", name)])(extra))

let stored =
    (let f =
        pick(given (extra) -> appendList([("s", "t" + Ashes.Text.fromInt(5))])(extra))
    in (f([("u", "v")]), f([])))

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(build(["a" + Ashes.Text.fromInt(n), "b"])))

let kept = build(["k" + Ashes.Text.fromInt(1), "m"])

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let total = churn(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + render(kept) + (match stored with
    | (a, b) -> render(a) + render(b)) + Ashes.Text.fromInt(total + burned))
