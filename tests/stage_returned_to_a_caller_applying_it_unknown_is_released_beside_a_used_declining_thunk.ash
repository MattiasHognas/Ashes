// expect: used! q7 q7 q13 q5 11 5 q1 q22 0 6 7893 1000
// A function returning a curry stage, passed to a generic function that applies it to two arguments
// (`nameOf g = g(1)(2)`): the caller knows neither the stage nor what the result views, and the
// stage, a counted closure of its own, stayed live with its environment on every call. A stage over
// a fresh record, over a let's record, by a named function; a final stage returning the record
// itself or the captured string, both read after 1,000 further allocations; 0, 1 and 1,000 calls.
type Rt =
    | cmpFn: Int
    | width: Int

let rtOf (runtime: Maybe(Rt)) =
    match runtime with
        | Some(defined) -> defined
        | None -> Ashes.IO.panic("no runtime")

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let num (n: Int) = Ashes.Text.fromInt(n)

let fresh n = Some(Rt(cmpFn = n, width = n + 1))

let emitAdd (prefix: Str) (runtime: Rt) value = prefix + num(runtime.cmpFn + value + runtime.width)

let pickRecord (p: Str) (r: Rt) v = r

let pickText (p: Str) (r: Rt) v = p

let nameOf g = g(1)(2)

let flipped f x y = f(y)(x)

let named u =
    u + 1
    |> fresh
    |> rtOf
    |> emitAdd("q")

let inLine =
    nameOf(given (u) ->
        u + 1
        |> fresh
        |> rtOf
        |> emitAdd("q"))

let byLet =
    nameOf(given (u) ->
        let r =
            u + 4
            |> fresh
            |> rtOf
        in emitAdd("q")(r))

let record =
    nameOf(given (u) ->
        u + 4
        |> fresh
        |> rtOf
        |> pickRecord("q" + num(u)))

let text =
    nameOf(given (u) ->
        u
        |> fresh
        |> rtOf
        |> pickText("q" + num(u)))

let turned =
    flipped(given (u) ->
        u
        |> fresh
        |> rtOf
        |> pickText("q" + num(u)))("x")(22)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let r =
            nameOf(given (u) ->
                u
                |> fresh
                |> rtOf
                |> pickRecord("q"))
        in
            loop(i - 1)(acc + r.cmpFn + r.width + Ashes.Text.byteLength(nameOf(given (u) ->
                i
                |> fresh
                |> rtOf
                |> pickText("q" + num(i)))) + 1)

let counts =
    num(loop(0)(0)) + " " + num(loop(1)(0)) + " " + num(loop(1000)(0))

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + nameOf(named) + " " + inLine + " " + byLet + " " + flipped(named)(2)(0) + " " + num(record.cmpFn + record.width) + " " + num(record.cmpFn) + " " + text + " " + turned + " " + counts + " " + num(Ashes.Collection.List.length(noise)))
