// expect: used! a a a a 1,2 1,2,3,4,5 1,2,3,4,5 a 1 1:2,3,4,5 1:1,2,3,4,5 a: 1,2,3,4 5 1,2,3,4,5 a.2.5.8 1 1,2,3,4,5 1:1,2,3,4,5 a.2.5.8.11.14.17.20.23.26.29.32.35.38.41.44.47.50.53.56.59.62.65.68.71.74.77.80.83.86.89.92.95.98,1,2,3 123638
// A loop matches its parameter, a cell of a type that stays in the arena, and replaces it with a cell
// over a name the pattern bound: the head of the cell's list. The reference taken for the new cell
// waits in a slot the next turn through the arm stored over, one text a turn; what the slot holds
// is now kept until the loop returns. Beside it a loop that reads the name again a turn later.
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
        match last with
            | Jobs(h :: t) -> named(i + 1)(n)(Name(h))
            | _ ->
                []
                |> churn(2 + i % 3)
                |> Jobs
                |> named(i + 1)(n)

let recursive split i n last =
    if i == n
    then show(last)
    else
        match last with
            | Jobs(h :: t) ->
                let w = Two(h)(t)
                in split(i + 1)(n)(w)
            | Two(s, js) -> split(i + 1)(n)(Jobs(js))
            | _ ->
                []
                |> churn(5)
                |> Jobs
                |> split(i + 1)(n)

let recursive rebuilt i n last =
    if i == n
    then show(last)
    else
        match last with
            | Jobs(h :: t) ->
                let w =
                    t
                    |> Ashes.Collection.List.append(churn(1)([]))
                    |> Two(h)
                in rebuilt(i + 1)(n)(w)
            | Two(s, js) -> rebuilt(i + 1)(n)(Jobs(js))
            | _ ->
                []
                |> churn(5)
                |> Jobs
                |> rebuilt(i + 1)(n)

let recursive passedOn i n last =
    if i == n
    then show(last)
    else
        match last with
            | Jobs(h :: t) ->
                t
                |> Two(h)
                |> passedOn(i + 1)(n)
            | Two(s, js) -> passedOn(i + 1)(n)(Name(s + "." + Ashes.Text.fromInt(i)))
            | Name(s) -> passedOn(i + 1)(n)(Jobs(s :: churn(i % 4)([])))
            | other -> passedOn(i + 1)(n)(other)

let round n = named(0)(n)(Name("a")) + " " + split(0)(n)(Name("a")) + " " + rebuilt(0)(n)(Name("a")) + " " + passedOn(0)(n)(Name("a"))

let recursive rounds i n acc =
    if i == n
    then acc
    else
        rounds(i + 1)(n)(acc + Ashes.Text.byteLength(round(i % 23)))

Ashes.IO.print(usedThunk(Unit) + " " + round(0) + " " + round(1) + " " + round(2) + " " + round(9) + " " + round(100) + " " + Ashes.Text.fromInt(rounds(0)(4000)(0)))
