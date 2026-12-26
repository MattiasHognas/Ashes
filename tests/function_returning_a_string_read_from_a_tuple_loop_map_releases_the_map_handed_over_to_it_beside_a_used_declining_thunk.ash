// expect: used! v99v6 v2 v1 noneshort 200000 1000
// A function matching a tuple-state loop's result whose accumulator element stays unresolved
// (`[] :: acc`) and returning a string read out of the loop's map: the loop hands the map
// over to the function, which keeps it in an owned slot released behind the returned string's
// own copy, called once, in an `if` between two reads, and 100,000 times; read after further
// allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive driveS i m acc =
    if i == 0
    then (m, acc)
    else
        driveS(i - 1)(Ashes.Collection.Map.setInt(i)("v" + Ashes.Text.fromInt(i))(m))([] :: acc)

let inside (n: Int) =
    match driveS(n)(Ashes.Collection.Map.empty)([]) with
        | (m, acc) ->
            match Ashes.Collection.Map.getInt(n - 1)(m) with
                | Some(v) -> v
                | None -> "none"

let recursive many k acc =
    if k == 0
    then acc
    else
        many(k - 1)(acc + Ashes.Text.byteLength(inside(3)))

let twice (n: Int) =
    match driveS(n)(Ashes.Collection.Map.empty)([]) with
        | (m, _acc) ->
            match (Ashes.Collection.Map.getInt(1)(m), Ashes.Collection.Map.getInt(n)(m)) with
                | (Some(v), Some(w)) ->
                    if n > 2
                    then v
                    else w
                | _ -> "short"

let a = inside(100) + inside(7)

let b = twice(2)

let c = twice(7)

let d = inside(0) + twice(0)

let e = many(100000)(0)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + a + " " + b + " " + c + " " + d + " " + Ashes.Text.fromInt(e) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
