// expect: 1300000,23,11,0|1800000,23,11,0|3893
// A loop that hands its text parameter on unchanged, conses the text and a slice of it onto the
// list it returns, and runs both on worker threads (over the parent's text) and called directly
// (over a text whose owner returns before the list is read).
import Ashes.IO
import Ashes.Task.Parallel
import Ashes.Text
let recursive gather (text: Str) (i: Int) (acc: List(Str)) =
    if i == 0
    then acc
    else gather(text)(i - 1)(text :: Ashes.Text.take(text)(i % 7 + 1) :: acc)

let recursive totalLength (items: List(Str)) (sum: Int) =
    match items with
        | [] -> sum
        | s :: rest -> totalLength(rest)(sum + Ashes.Text.byteLength(s))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let build (n: Int) = "seed" + Ashes.Text.fromInt(n) + "tail"

let work pair =
    match pair with
        | (text, n) -> gather(text)(n)([])

let direct (n: Int) =
    (let text = build(n)
    in gather(text)(n)([]))

let recursive sums (lists: List(List(Str))) (acc: List(Str)) =
    match lists with
        | [] -> acc
        | l :: rest ->
            sums(rest)(Ashes.Text.fromInt(totalLength(l)(0)) :: acc)

let viaWorkers (n: Int) =
    (let text = build(n)
    in Ashes.Task.Parallel.map(work)([(text, 0), (text, 1), (text, 2), (text, 100000)]))

let fromWorkers = viaWorkers(7)

let fromDirect = [direct(0), direct(1), direct(2), direct(100000)]

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.join(",")(sums(fromWorkers)([])) + "|" + Ashes.Text.join(",")(sums(fromDirect)([])) + "|" + Ashes.Text.fromInt(totalLength(noise)(0)))
