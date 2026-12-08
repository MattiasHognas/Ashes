// expect: 8890 8890 8890
// A worker's list result is copied out at the join and kept by the parent, which then makes
// 1,000 further string lists before reading the result again.
import Ashes.Task.Parallel
import Ashes.Text
import Ashes.IO
let recursive build i n acc =
    if i >= n
    then acc
    else build(i + 1)(n)(Ashes.Text.fromInt(i) :: acc)

let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let recursive churn i acc =
    if i >= 1000
    then acc
    else
        churn(i + 1)(acc + total(0)(build(0)(20)([])))

let kept =
    match Ashes.Task.Parallel.both(given (_u) -> build(0)(2500)([]))(given (_u) -> build(0)(2500)([])) with
        | (a, b) -> (a, b)

let first =
    match kept with
        | (a, _) -> total(0)(a)

let noise = churn(0)(0)
in
    match kept with
        | (a, b) ->
            Ashes.IO.print(Ashes.Text.fromInt(first) + " " + Ashes.Text.fromInt(total(0)(a)) + " " + Ashes.Text.fromInt(total(0)(b) + noise - noise))
