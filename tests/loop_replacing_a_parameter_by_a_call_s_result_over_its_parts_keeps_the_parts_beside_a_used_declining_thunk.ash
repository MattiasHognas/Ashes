// expect: used! 1,2,3;kept:1,2,3;kept:1,2,3;1,2;s:1,2#1000#1,2,3;kept:1,2,3;kept:1,2,3;1,2;s:1,2|t:4,5,6;3,4,5,6#1000#t:4,5,6;3,4,5,6|1,2,3;kept:1#1000#1,2,3;kept:1|1,2;8m:1,2#1000#1,2;8m:1,2|1,2;4m:1#1000#1,2;4m:1|1,2,3,4#1000#1,2,3,4|kept:1,2,3;1,2,3;t:2,3,4,5,6;kept:1,2;1,2;g:1,2,3,4#1000#kept:1,2,3;1,2,3;t:2,3,4,5,6;kept:1,2;1,2;g:1,2,3,4|1,2,3,4
// The self call replaces the loop's counted parameter by a call's result that holds a part of it,
// its list, the list's tail, or a list of the whole program: an arena cell another function built,
// which took no reference to what it holds. The counted copy the parameter takes of the cell
// released those parts as the cell's own, and the replaced parameter released them too (a crash):
// written in the call, bound by a let, on one branch, and shifted between two parameters.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Jobs(List(Str))
    | Two(Str, List(Str))

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let keep r =
    match r with
        | Jobs(js) -> Two("kept")(js)
        | other -> other

let swap r =
    match r with
        | Jobs(js) -> Two("s")(js)
        | Two(s, js) -> Jobs(js)

let tailOf r =
    match r with
        | Jobs(_ :: rest) -> Two("t")(rest)
        | Two(s, h :: rest) -> Jobs(rest)
        | other -> other

let fresh n =
    []
    |> churn(1 + n % 3)
    |> Jobs

let mix r n =
    match r with
        | Jobs(js) -> Two(Ashes.Text.fromInt(n) + "m")(js)
        | Two(s, js) ->
            if n % 3 == 0
            then Two(s + "+")(js)
            else
                []
                |> churn(2)
                |> Jobs

let show a =
    match a with
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let recursive loopKeep i n last =
    if i == n
    then last
    else
        last
        |> keep
        |> loopKeep(i + 1)(n)

let recursive loopSwap i n last =
    if i == n
    then last
    else
        let w = swap(last)
        in loopSwap(i + 1)(n)(w)

let recursive loopTail i n last =
    if i == n
    then last
    else
        if i % 6 == 0
        then
            []
            |> churn(6)
            |> Jobs
            |> loopTail(i + 1)(n)
        else
            last
            |> tailOf
            |> loopTail(i + 1)(n)

let recursive loopFresh i n last =
    if i == n
    then last
    else
        let w = fresh(i)
        in
            if i % 2 == 0
            then loopFresh(i + 1)(n)(w)
            else
                w
                |> keep
                |> loopFresh(i + 1)(n)

let recursive loopMix i n last =
    if i == n
    then last
    else
        let w =
            if i % 4 == 3
            then fresh(i)
            else mix(last)(i)
        in loopMix(i + 1)(n)(w)

let recursive loopShift i n older last =
    if i == n
    then [older, last]
    else
        i
        |> mix(older)
        |> loopShift(i + 1)(n)(swap(last))

let shared = churn(4)([])

let overShared n =
    if n % 2 == 0
    then Jobs(shared)
    else Two("g")(shared)

let recursive loopShared i n last =
    if i == n
    then last
    else
        i
        |> overShared
        |> loopShared(i + 1)(n)

let afterBurn xs =
    (let noise = churn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

let start n =
    []
    |> churn(n)
    |> Jobs

Ashes.IO.print(usedThunk(Unit) + " " + afterBurn([3
|> start
|> loopKeep(0)(0), 3
|> start
|> loopKeep(0)(1), 3
|> start
|> loopKeep(0)(3), 2
|> start
|> loopSwap(0)(4), 2
|> start
|> loopSwap(0)(5)]) + "|" + afterBurn([1
|> start
|> loopTail(0)(4), 1
|> start
|> loopTail(0)(9)]) + "|" + afterBurn([1
|> start
|> loopFresh(0)(3), 1
|> start
|> loopFresh(0)(4)]) + "|" + afterBurn([3
|> start
|> loopMix(0)(6), 3
|> start
|> loopMix(0)(9)]) + "|" + afterBurn(2
|> start
|> loopShift(0)(5)(start(1))) + "|" + afterBurn([1
|> start
|> loopShared(0)(5)]) + "|" + afterBurn([3
|> start
|> loopKeep(0)(20000), 3
|> start
|> loopSwap(0)(20000), 3
|> start
|> loopTail(0)(20000), 3
|> start
|> loopFresh(0)(20000), 3
|> start
|> loopMix(0)(20000), 3
|> start
|> loopShared(0)(20000)]) + "|" + Ashes.Text.join(",")(shared))
