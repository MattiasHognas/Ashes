// expect: used! v7 2000 1000
// The declining helper is used: called once, its result printed before the rest.
// A loop whose state is a tuple of a Map and a list: every iteration matches the tuple, sets a key
// through the closure Map.setInt returns and conses onto the list. The call's result is kept in
// an owned slot of the loop, so the map an earlier iteration returned is released at the back
// edge. The result is read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let label (i: Int) = "v" + Ashes.Text.fromInt(i)

let recursive drive i state =
    match state with
        | (m, acc) ->
            if i == 0
            then (m, acc)
            else
                drive(i - 1)((Ashes.Collection.Map.setInt(i)(label(i))(m), i :: acc))

match drive(2000)((Ashes.Collection.Map.empty, [])) with
    | (m, acc) ->
        let noise = churn(1000)([])
        in
            match Ashes.Collection.Map.getInt(7)(m) with
                | Some(v) ->
                    Ashes.IO.print(v + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(acc)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
                | None -> Ashes.IO.print("none")
