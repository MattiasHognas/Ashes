// expect: used! 345 1000
// The declining helper is used: called once, its result printed before the rest.
// A function matches the tuple result of a call whose element type is still unresolved at the
// call (`[] :: acc`) and returns a scalar: its result can hold no part of the map the callee
// hands over, so the function keeps that part in an owned slot and releases it at its return.
// A second function returns the map itself, where the request stays withdrawn.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive drive i m acc =
    if i == 0
    then (m, acc)
    else
        drive(i - 1)(Ashes.Collection.Map.setInt(i)(i * 3)(m))([] :: acc)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let look k m =
    match Ashes.Collection.Map.getInt(k)(m) with
        | Some(v) -> v
        | None -> 0

let inside (n: Int) =
    match drive(n)(Ashes.Collection.Map.empty)([]) with
        | (m, acc) -> look(3)(m) + Ashes.Collection.List.length(acc)

let whole (n: Int) =
    match drive(n)(Ashes.Collection.Map.empty)([]) with
        | (m, acc) -> m

let a = inside(100)

let kept = whole(30)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(a + inside(50) + look(29)(kept) + look(30)(kept)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
