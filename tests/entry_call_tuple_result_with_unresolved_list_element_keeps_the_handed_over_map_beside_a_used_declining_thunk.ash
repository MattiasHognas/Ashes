// expect: used! v7 [] 1000 1000
// The declining helper is used: called once, its result printed before the rest.
// The entry code calls a loop returning a tuple of a Map and a list whose element type is still
// unresolved at the call, so the result is not copied out under the contract. The loop hands the
// map over on request and the entry code keeps that reference in an owned slot it releases at
// its end; the map is read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive callAll fs =
    match fs with
        | [] -> ""
        | f :: rest -> f("<") + "|" + callAll(rest)

let recursive drive i m acc =
    if i == 0
    then (m, acc)
    else
        drive(i - 1)(Ashes.Collection.Map.setInt(i)("v" + Ashes.Text.fromInt(i))(m))([] :: acc)

match drive(1000)(Ashes.Collection.Map.empty)([]) with
    | (m, acc) ->
        let noise = churn(1000)([])
        in
            match Ashes.Collection.Map.getInt(7)(m) with
                | Some(v) ->
                    match acc with
                        | fs :: _ ->
                            Ashes.IO.print(v + " [" + callAll(fs) + "] " + Ashes.Text.fromInt(Ashes.Collection.List.length(acc)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
                        | _ -> Ashes.IO.print("empty")
                | None -> Ashes.IO.print("none")
