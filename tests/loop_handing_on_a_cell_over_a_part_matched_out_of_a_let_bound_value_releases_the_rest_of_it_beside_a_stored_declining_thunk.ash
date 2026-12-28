// expect: used! a a a a a a0 0  0:1,2 1:2,3 0 0a 1 1 1:1,2 lit 1,2 10 8 1,2 8:1,2 1:2,3 1,2 87 44783
// A loop binds a cell to a name, matches it and hands the next turn a cell over one of the matched
// parts. The part resolved to the owner of the whole cell, which then counted as moved into the new
// cell: the matched cell and its other parts were released by nobody, once a turn. The new cell now
// takes a reference of its own to the part and the back edge releases the matched cell.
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

let recursive named i n last =
    if i == n
    then show(last)
    else
        let w =
            let js = churn(2)([])
            in
                Two(Ashes.Text.fromInt(i))(js)
        in
            match w with
                | Two(s, js) -> named(i + 1)(n)(Name(s))
                | other -> named(i + 1)(n)(other)

let recursive listed i n last =
    if i == n
    then show(last)
    else
        let w =
            []
            |> churn(i % 3)
            |> Two(Ashes.Text.fromInt(i))
        in
            match w with
                | Two(s, js) -> listed(i + 1)(n)(Jobs(js))
                | _ -> listed(i + 1)(n)(Name("x"))

let recursive both i n last =
    if i == n
    then show(last)
    else
        let w =
            []
            |> churn(2)
            |> Two(Ashes.Text.fromInt(i))
        in
            match w with
                | Two(s, js) ->
                    js
                    |> Two(s)
                    |> both(i + 1)(n)
                | _ -> both(i + 1)(n)(Name("x"))

let recursive nested i n last =
    if i == n
    then show(last)
    else
        let w =
            []
            |> churn(3)
            |> Two("lit")
        in
            match w with
                | Two(s, h :: t) ->
                    if i % 2 == 0
                    then
                        t
                        |> Two(h)
                        |> nested(i + 1)(n)
                    else nested(i + 1)(n)(Name(s))
                | _ -> nested(i + 1)(n)(Name("x"))

let recursive mixed i n last =
    if i == n
    then show(last)
    else
        let w =
            []
            |> churn(2)
            |> Two(Ashes.Text.fromInt(i))
        in
            match w with
                | Two(s, js) ->
                    if i % 3 == 0
                    then mixed(i + 1)(n)(Name(s))
                    else
                        if i % 3 == 1
                        then mixed(i + 1)(n)(Jobs(js))
                        else mixed(i + 1)(n)(last)
                | _ -> mixed(i + 1)(n)(Name("x"))

let recursive counted i n last acc =
    if i == n
    then show(last) + Ashes.Text.fromInt(acc)
    else
        let w =
            []
            |> churn(2)
            |> Two(Ashes.Text.fromInt(i))
        in
            match w with
                | Two(s, js) ->
                    if i + 1 == n
                    then show(Name(s)) + show(last)
                    else counted(i + 1)(n)(Name(s))(acc + Ashes.Text.byteLength(s))
                | other -> counted(i + 1)(n)(other)(acc)

let round n = named(0)(n)(Name("a")) + " " + listed(0)(n)(Name("a")) + " " + both(0)(n)(Name("a")) + " " + nested(0)(n)(Name("a")) + " " + mixed(0)(n)(Name("a")) + " " + counted(0)(n)(Name("a"))(0)

let recursive rounds i n acc =
    if i == n
    then acc
    else
        rounds(i + 1)(n)(acc + Ashes.Text.byteLength(round(i % 23)))

Ashes.IO.print(usedThunk(Unit) + " " + round(0) + " " + round(1) + " " + round(2) + " " + round(9) + " " + Ashes.Text.fromInt(rounds(0)(2000)(0)))
