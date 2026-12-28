// expect: t5#t6/t6#t1,t2/t2|t2|t6/t6|t4,t5/t5#t9#26777
// A trait method answers a value of a type with a function field, built around the closure of its
// argument or a new one. A loop hands the answer on as its state, from the state alone or from a
// value the round matched out of a list; other callers keep the answers in a list, match one at
// once, or drop it. Run for 200 rounds over 0 to 6 steps.
type Hold =
    | Fn(Str, Unit -> Str)
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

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
            Ls([tx(i), tx(i + 1)])(given (k: Int) -> tx(k + i))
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

trait Adv(a) =
    | adv : a -> a -> a
    | next : a -> a

implement Adv(Hold) =
    | adv =
        given (x) ->
            given (o) ->
                match x with
                    | Fn(s, f) ->
                        Fn(f(Unit))(f)
                    | Ls(js, g) ->
                        1
                        |> g
                        |> Plain
                    | Plain(s) ->
                        Fn(s)(given (u: Unit) -> s)
    | next =
        given (x) ->
            match x with
                | Fn(s, f) ->
                    Fn(f(Unit))(f)
                | Ls(js, g) -> Ls(js)(g)
                | Plain(s) -> Plain(s)

let recursive loop i n st =
    if i == n
    then st
    else
        let w = mks(i)
        in
            match w with
                | x :: _ ->
                    if i % 2 == 0
                    then
                        st
                        |> Adv.adv(x)
                        |> loop(i + 1)(n)
                    else
                        st
                        |> Adv.adv(st)
                        |> loop(i + 1)(n)
                | [] ->
                    st
                    |> Adv.adv(st)
                    |> loop(i + 1)(n)

let recursive step i n st =
    if i == n
    then st
    else
        st
        |> Adv.next
        |> step(i + 1)(n)

let recursive gather i acc =
    if i == 0
    then acc
    else
        gather(i - 1)(Adv.next(mk(i)) :: acc)

let once i =
    match i + 1
    |> mk
    |> Adv.adv(mk(i)) with
        | Fn(s, f) -> f(Unit)
        | Ls(js, g) -> g(2)
        | Plain(s) -> s

let dropped i =
    (let v =
        i
        |> mk
        |> Adv.next
    in i)

let showAll vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(900
        |> mk
        |> loop(0)(i % 7)
        |> show) + Ashes.Text.byteLength(i
        |> mk
        |> step(0)(i % 7)
        |> show) + Ashes.Text.byteLength([]
        |> gather(i % 7)
        |> showAll) + Ashes.Text.byteLength(once(i)) + dropped(i))

Ashes.IO.print(show(900
|> mk
|> loop(0)(5)) + "#" + show(3
|> mk
|> step(0)(3)) + "#" + showAll(gather(4)([])) + "#" + once(6) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
