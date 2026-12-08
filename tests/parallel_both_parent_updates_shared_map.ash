// expect: 99999|9950000|199000
// The parent thread rebuilds a map the worker is reading: the left thunk of `both` runs on the
// parent and updates the captured map 100,000 times while the right thunk, on a worker, reads the
// same captured map 100,000 times. The capture keeps the map shared, so the parent's updates copy
// it instead of rewriting the cells the worker reads.
import Ashes.Task.Parallel
import Ashes.Collection.Map
import Ashes.Text
import Ashes.IO
let recursive fill i m =
    if i >= 200
    then m
    else
        m
        |> Ashes.Collection.Map.set(i)(i * 1000)
        |> fill(i + 1)

let recursive update i m =
    if i >= 100000
    then m
    else
        m
        |> Ashes.Collection.Map.set(i % 200)(i)
        |> update(i + 1)

let recursive reads i total m =
    if i >= 100000
    then total
    else
        match Ashes.Collection.Map.get(i % 200)(m) with
            | Some(v) -> reads(i + 1)(total + v / 1000)(m)
            | None -> reads(i + 1)(total)(m)

let shared = fill(0)(Ashes.Collection.Map.empty)

let lookup k m =
    match Ashes.Collection.Map.get(k)(m) with
        | Some(v) -> v
        | None -> -1

let pair =
    match Ashes.Task.Parallel.both(given (_u) ->
        shared
        |> update(0)
        |> lookup(199))(given (_u) -> reads(0)(0)(shared)) with
        | (a, b) -> Ashes.Text.fromInt(a) + "|" + Ashes.Text.fromInt(b)
in
    Ashes.IO.print(pair + "|" + Ashes.Text.fromInt(lookup(199)(shared)))
