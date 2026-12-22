// expect: used! p8 z203 1000
// A loop whose two exits build arena tuples of its counted closure parameters, in either order:
// each exit's tuple holds a retain of each closure, handed to the caller that copies the tuple.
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

let recursive pick n a b =
    if n == 0
    then (a, b)
    else
        if n == 1
        then (b, a)
        else
            let r =
                n
                |> fresh
                |> rtOf
            in
                let f = emitAdd("p")(r)
                in
                    if n % 3 == 0
                    then pick(n - 1)(f)(a)
                    else pick(n - 1)(b)(a)

let h =
    match 50
    |> fresh
    |> rtOf
    |> emitAdd("y")
    |> pick(3)(100
    |> fresh
    |> rtOf
    |> emitAdd("z")) with
        | (a, b) ->
            let junk = churn(1000)([])
            in
                a(1) + " " + b(2) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk))

Ashes.IO.print(h)
