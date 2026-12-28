// expect: t903/t903#t3/t3#t3/t3#t2/t2#t27/t27#1000#948
// A loop answers, at its exit, a constructor it takes out of a let tuple: one field is the text of a
// call of the closure matched out of its state, the other is that closure.
type Hold =
    | Fn(Str, Unit -> Str)
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn k n acc =
    match n with
        | 0 -> acc
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k) + "x" + Ashes.Text.fromInt(n) :: acc)

let ls i =
    if i % 5 == 4
    then []
    else churn(i)(i % 3)([tx(i), tx(i + 1)])

let cl s =
    given (u: Unit) -> s

let mk i =
    match i % 3 with
        | 0 ->
            i + 3
            |> tx
            |> cl
            |> Fn(tx(i))
        | 1 ->
            Ls(ls(i))(given (k: Int) -> tx(k + i))
        | _ ->
            i
            |> tx
            |> Plain

let show v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100), mk(i + 200)]

let recursive loop i n st =
    if i == n
    then
        let w =
            (match st with
                | Fn(s, f) ->
                    Fn(f(Unit))(f)
                | Ls(js, g) ->
                    1
                    |> g
                    |> Plain
                | Plain(s) ->
                    Fn(s)(given (u: Unit) -> s), i)
        in
            match w with
                | (a, b) -> a
    else
        match mks(i) with
            | x :: _ ->
                loop(i + 1)(n)(if i % 2 == 0
                then x
                else st)
            | [] -> loop(i + 1)(n)(st)

let walk n =
    900
    |> mk
    |> loop(0)(n)

let showRes v = show(v)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let kept = [walk(0), walk(1), walk(2), walk(3), walk(25)]

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(i % 7
        |> walk
        |> showRes))

Ashes.IO.print(Ashes.Text.join("#")(Ashes.Collection.List.map(showRes)(kept)) + "#" + Ashes.Text.fromInt(noise) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
