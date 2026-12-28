// expect: ran t3t1,t2
// The value of the program's last line is released at exit: a task that is never run, over a text of its own.

let tx i = "t" + Ashes.Text.fromInt(i)

let top = [tx(1), tx(2)]

let held = tx(3)

let show = Ashes.IO.print("ran " + held + Ashes.Text.join(",")(top))

async(tx(3) + held)
