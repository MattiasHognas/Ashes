// expect: used! p4 1000
// A curry stage closure over a record a let owns replaces the loop parameter on odd iterations and
// is handed on unchanged on even ones: the record of a replaced closure is released, the kept one read.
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

let recursive pick n best =
    if n == 0
    then best
    else
        let r =
            n
            |> fresh
            |> rtOf
        in
            let f = emitAdd("p")(r)
            in
                if n % 2 == 0
                then pick(n - 1)(best)
                else pick(n - 1)(f)

let h =
    100
    |> fresh
    |> rtOf
    |> emitAdd("z")
    |> pick(1000)

let junk = churn(1000)([])

Ashes.IO.print(h(1) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
