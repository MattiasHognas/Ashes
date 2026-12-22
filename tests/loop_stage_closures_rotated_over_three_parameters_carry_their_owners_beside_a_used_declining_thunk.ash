// expect: used! p10 y102 x42 1000
// Three loop parameters holding curry stage closures rotate on most back edges and one takes a
// new closure on the others: each owner slot moves with its closure, the one replaced is released,
// and every closure the loop returns still reads its record after further allocations.
type Rt =
    | cmpFn: Int
    | width: Int

let rtOf (runtime: Maybe(Rt)) =
    match runtime with
        | Some(defined) -> defined
        | None -> Ashes.IO.panic("no runtime")

let emitAdd (prefix: Str) (runtime: Rt) value = prefix + Ashes.Text.fromInt(runtime.cmpFn + value + runtime.width)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let fresh n = Some(Rt(cmpFn = n, width = n + 1))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive pick n a b c =
    if n == 0
    then (a, b, c)
    else
        let r =
            n
            |> fresh
            |> rtOf
        in
            let f = emitAdd("p")(r)
            in
                if n % 4 == 0
                then pick(n - 1)(f)(b)(c)
                else pick(n - 1)(c)(a)(b)

let h =
    match 20
    |> fresh
    |> rtOf
    |> emitAdd("x")
    |> pick(100000)(100
    |> fresh
    |> rtOf
    |> emitAdd("z"))(50
    |> fresh
    |> rtOf
    |> emitAdd("y")) with
        | (a, b, c) ->
            let junk = churn(1000)([])
            in
                a(1) + " " + b(1) + " " + c(1) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk))

Ashes.IO.print(h)
