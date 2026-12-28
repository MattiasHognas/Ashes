// expect: used! 14006 1000
// A function whose result is another function's tuple result (a map and a list built in a loop)
// copies that result onto the counted heap at its return. The parts the callee hands over stay in
// the forwarder's owned slots until the copy has taken references of its own, then are released.
// Called in a loop, through a second forwarder, and kept past further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let fwd (n: Int) = drive(n)(Ashes.Collection.Map.empty)([])

let recursive many i total =
    if i == 0
    then total
    else
        match fwd(5) with
            | (m, acc) -> many(i - 1)(total + look(3)(m) + Ashes.Collection.List.length(acc))

let fwd2 (n: Int) = fwd(n + 1)

let kept = fwd2(3)

let t = many(1000)(0)

let noise = churn(1000)([])

match kept with
    | (m, acc) ->
        Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(t + look(2)(m)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
