// expect: used! c1|c1|c1,c1,c1,c1|o1.1|1000;c1,2|c1,2|c1,2,c1,2,c1,2,f1|o1,2.1|1000;c1,2|c1,2|c1,2,c1,2,c1,2,3,f2|o1,2.2|1000;me.1|me.1|me.1,c1,2,me.1,f1|o1.2|1000;me.1|me.1|me.1,c1,2,me.1,f4|o1.2|1000;me.1|me.1|me.1,c1,2,me.1,f8|o1.2|1000;c1,2|c1,2|c1,2,c1,2,c1,2,f100000|o1,2.100000|1000;me.1|me.1|me.1,c1,2,me.1,f50001|o1.2|1000;7318
// A loop over a parameter of a type with a function field builds a counted cell for the next round,
// answers the parameter at one exit and a new cell at another, or at a third a cell a let bound. The
// parameter's slot holds the successors of the back edges and is no join of cells the function owns:
// taken for one, the parameter was kept a second time and released twice. Called directly, through a
// let and in a list, for 0, 1, 2 and 100,000 rounds, each read after 1,000 further allocations.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type H =
    | Cell(List(Str))
    | Mix(Str, List(Str))
    | Fn(Int -> Int)

type One =
    | One(List(Str), Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let join = Ashes.Text.join(",")

let showH h =
    match h with
        | Cell(js) -> "c" + join(js)
        | Mix(s, js) -> "m" + s + "." + join(js)
        | Fn(f) ->
            "f" + Ashes.Text.fromInt(f(1))

let showOne o =
    match o with
        | One(js, f) ->
            "o" + join(js) + "." + Ashes.Text.fromInt(f(1))

let size u =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let recursive two i n stop held =
    if i == n
    then held
    else
        if i == stop
        then
            []
            |> churn(1)
            |> Mix("e")
        else
            []
            |> churn(2)
            |> Cell
            |> two(i + 1)(n)(stop)

let recursive onlyHeld i n held =
    if i == n
    then held
    else
        []
        |> churn(2)
        |> Cell
        |> onlyHeld(i + 1)(n)

let recursive three i n stop held =
    if i == n
    then held
    else
        if i == stop
        then
            []
            |> churn(1)
            |> Mix("e")
        else
            if i == stop + 2
            then
                let made =
                    []
                    |> churn(3)
                    |> Cell
                in made
            else
                []
                |> churn(2)
                |> Cell
                |> three(i + 1)(n)(stop)

let recursive single i n stop held =
    if i == n
    then held
    else
        if i == stop
        then
            One(churn(1)([]))(given (x) -> x + 1)
        else
            (given (x) -> x + i)
            |> One(churn(2)([]))
            |> single(i + 1)(n)(stop)

let recursive fns i n stop held =
    if i == n
    then held
    else
        if i == stop
        then
            Fn(given (x) -> x + stop)
        else
            fns(i + 1)(n)(stop)(Fn(given (x) -> x + i))

let round n stop =
    (let direct =
        Cell(churn(1)([]))
        |> two(0)(n)(stop)
        |> showH
    in
        let kept =
            []
            |> churn(1)
            |> Cell
            |> two(0)(n)(stop)
        in
            let listed =
                [[]
                |> churn(1)
                |> Cell
                |> two(0)(n)(stop), []
                |> churn(1)
                |> Cell
                |> onlyHeld(0)(n), []
                |> churn(1)
                |> Cell
                |> three(0)(n)(stop), []
                |> churn(1)
                |> Cell
                |> fns(0)(n)(stop)]
            in
                let o =
                    (given (x) -> x)
                    |> One(churn(1)([]))
                    |> single(0)(n)(stop)
                in
                    let pad = size(0)
                    in
                        direct + "|" + showH(kept) + "|" + join(Ashes.Collection.List.map(showH)(listed)) + "|" + showOne(o) + "|" + Ashes.Text.fromInt(pad))

let recursive rounds k acc =
    if k == 0
    then acc
    else
        rounds(k - 1)(acc + Ashes.Text.byteLength(round(k % 7)(k % 5 - 1)))

Ashes.IO.print(usedThunk(Unit) + " " + round(0)(-1) + ";" + round(1)(-1) + ";" + round(2)(-1) + ";" + round(2)(0) + ";" + round(9)(3) + ";" + round(9)(7) + ";" + round(100000)(-5) + ";" + round(100000)(50000) + ";" + Ashes.Text.fromInt(rounds(200)(0)))
