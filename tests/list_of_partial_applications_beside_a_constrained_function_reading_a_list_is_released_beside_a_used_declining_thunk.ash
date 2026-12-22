// expect: used! q14q26q38 q11003q21005q31007 q11003q21005q31007 q14 0 18 18000 1000
// A list of partly applied functions read by a constrained function that also reads a top-level
// list: the counted stage retaining that list has a type that could stand for one the lowering had
// admitted to counted data, and the whole admission was given up for it, so the list's functions
// had no owner and stayed live. The functions are called through the list, one of them again after
// the list is read, and after 1,000 further allocations; 0, 1 and 1,000 calls.
type Rt =
    | cmpFn: Int
    | width: Int

let rtOf (runtime: Maybe(Rt)) =
    match runtime with
        | Some(defined) -> defined
        | None -> Ashes.IO.panic("no runtime")

let fresh n = Some(Rt(cmpFn = n, width = n + 1))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let emitAdd (prefix: Str) (runtime: Rt) value = prefix + Ashes.Text.fromInt(runtime.cmpFn + value + runtime.width)

let g u =
    u
    |> fresh
    |> rtOf
    |> emitAdd("q" + Ashes.Text.fromInt(u))

let fs = [g(1), g(2), g(3)]

let junk = churn(1000)([])

let recursive callAll xs acc =
    match xs with
        | [] -> acc
        | f :: rest ->
            callAll(rest)(acc + f(Ashes.Collection.List.length(junk)))

let recursive callEach (xs: List(Int -> Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | f :: rest -> callEach(rest)(acc + f(1))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.byteLength(callAll(fs)("")))

let first = callEach(fs)("")

let second = callAll(fs)("")

let third = callAll(fs)("")

let one =
    match fs with
        | f :: _ -> f(1)
        | [] -> "none"

let counts =
    Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(1000)(0))

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + first + " " + second + " " + third + " " + one + " " + counts + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
