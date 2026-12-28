// expect: 0,2,6,688895,4,2,1000;0,2,6,688895,4,2,1000;0,2,6,688895,4,2,1000;0,4,6,688900,2,4,1000;0,4,8,400000,4,4,1000
// A let binds a pair and hands it to a function that returns a part of its parameter through a
// closure handed to another call. The part is still read after the let has released the pair: the
// closure written in the call, bound by a let first, over a constructor holding the parameter, and
// over the second of two parameters. The last row returns a value the closure makes itself. Each
// over 0, 1, 2 and 100,000 calls, and with two results kept and read after 1,000 allocations.
type R =
    | Name(Str)
    | Two(Str, List(Str))

type Box =
    | Box((R, R), Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk =
    given (v) ->
        match v % 2 with
            | 1 -> Name(Ashes.Text.fromInt(v) + "n")
            | _ ->
                []
                |> churn(2)
                |> Two(Ashes.Text.fromInt(v) + "t")

let size a =
    match a with
        | Name(s) -> Ashes.Text.length(s)
        | Two(s, js) -> Ashes.Text.length(s) + Ashes.Collection.List.length(js)

let app f = f(0)

let viaParam p =
    app(given (v) ->
        match p with
            | (a, _) -> a)

let viaBound p =
    (let f =
        given (v) ->
            match p with
                | (a, _) -> a
    in app(f))

let viaBox p =
    (let box = Box(p)(1)
    in
        app(given (v) ->
            match box with
                | Box((a, _), _) -> a))

let viaTwo p q =
    app(given (v) ->
        match q with
            | (_, b) -> b)

let fresh p =
    app(given (v) ->
        match p with
            | (a, _) -> mk(v + 8))

let written n =
    (let arg = (mk(n), mk(n + 1))
    in viaParam(arg))

let bound n =
    (let arg = (mk(n), mk(n + 1))
    in viaBound(arg))

let boxed n =
    (let arg = (mk(n), mk(n + 1))
    in viaBox(arg))

let two n =
    (let unused = (mk(n + 2), mk(n + 3))
    in
        let arg = (mk(n), mk(n + 1))
        in viaTwo(unused)(arg))

let made n =
    (let arg = (mk(n), mk(n + 1))
    in fresh(arg))

let recursive total f n acc =
    match n with
        | 0 -> acc
        | _ ->
            total(f)(n - 1)(acc + size(f(n)))

let kept f =
    (let six = f(6)
    in
        let seven = f(7)
        in
            let filler = churn(1000)([])
            in
                Ashes.Text.fromInt(size(six)) + "," + Ashes.Text.fromInt(size(seven)) + "," + Ashes.Text.fromInt(Ashes.Collection.List.length(filler)))

let row f =
    Ashes.Text.fromInt(total(f)(0)(0)) + "," + Ashes.Text.fromInt(total(f)(1)(0)) + "," + Ashes.Text.fromInt(total(f)(2)(0)) + "," + Ashes.Text.fromInt(total(f)(100000)(0)) + "," + kept(f)

Ashes.IO.print(row(written) + ";" + row(bound) + ";" + row(boxed) + ";" + row(two) + ";" + row(made))
