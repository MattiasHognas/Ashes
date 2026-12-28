// expect: used! p6 1000
// A loop hands its first closure parameter to both positions on odd back edges and a new stage
// closure on even ones: the owner is retained for the second position, and the closure returned
// still reads its record after further allocations.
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
    then b
    else
        let r =
            n
            |> fresh
            |> rtOf
        in
            let f = emitAdd("p")(r)
            in
                if n % 2 == 0
                then pick(n - 1)(f)(b)
                else pick(n - 1)(a)(a)

let h =
    50
    |> fresh
    |> rtOf
    |> emitAdd("y")
    |> pick(100000)(100
    |> fresh
    |> rtOf
    |> emitAdd("z"))

let junk = churn(1000)([])

Ashes.IO.print(h(1) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
