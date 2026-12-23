// expect: used!51,1,21:1,2
// A loop replaces its cell with one over a list consed in place from a text matched out of the
// cell it replaces, turn after turn.
// Beside a stored declining thunk both the new cell and the cons cell stay in the arena, and the
// reference the cons cell took to the text was never given back: one text a call.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let recursive lp i n last =
    if i == n
    then show(last)
    else
        match last with
            | Jobs(h :: t) ->
                []
                |> churn(2)
                |> Two(h)
                |> lp(i + 1)(n)
            | Two(s, js) -> lp(i + 1)(n)(Jobs(s :: js))
            | _ ->
                []
                |> churn(3)
                |> Jobs
                |> lp(i + 1)(n)

Ashes.IO.print(usedThunk(Unit) + Ashes.Text.fromInt(Name("a")
|> lp(0)(301)
|> Ashes.Text.byteLength) + lp(0)(7)(Name("b")) + lp(0)(Ashes.Collection.List.length(Ashes.IO.args) + 4)(Name("c")))
